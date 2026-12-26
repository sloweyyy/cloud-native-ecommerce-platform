using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Amazon.S3.Model;
using Catalog.Application.Commands;
using Catalog.Application.Responses;
using Catalog.Core.Entities;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace Catalog.IntegrationTests;

public class ImageTests(ImageFixture fixture) : IClassFixture<ImageFixture>
{
    private const string Api = "/api/v1/Catalog";
    private const string Svg = """<svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>""";

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[20]];
    private static readonly byte[] WebP = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBPVP8 "u8, .. new byte[8]];

    private readonly HttpClient _api = fixture.Host.CreateClient();

    [Fact]
    public async Task Seed_products_store_a_key_and_the_API_answers_the_public_address()
    {
        var stored = await fixture.Database.Products.Find(p => p.Name.StartsWith("Acer")).ToListAsync();
        stored.ShouldNotBeEmpty();
        stored.ShouldAllBe(p => p.ImageFile.StartsWith("products/"));

        foreach (var product in stored)
            (await GetAsync(product.Id)).ImageFile.ShouldBe($"{fixture.PublicBase}/{product.ImageFile}");
    }

    [Theory]
    [InlineData("http://localstack:4566/ecommerce-product-images/")]
    [InlineData("https://ecommerce-product-images-083919813794.s3.us-east-1.amazonaws.com/")]
    public async Task Browser_loads_the_image_of_a_product_from_an_older_database(string oldBase)
    {
        var key = await StoreAsync();
        var product = await InsertAsync(oldBase + key);
        var expected = $"{fixture.PublicBase}/{key}";

        // Every read endpoint.
        (await GetAsync(product.Id)).ImageFile.ShouldBe(expected);
        foreach (var path in new[] { $"GetProductByProductName/{product.Name}", $"GetProductsByBrandName/{product.Brands.Name}" })
            (await _api.GetFromJsonAsync<List<ProductResponse>>($"{Api}/{path}"))!.Single().ImageFile.ShouldBe(expected);
        (await _api.GetFromJsonAsync<Page>($"{Api}/GetAllProducts?search={product.Name}"))!.Data.Single()
            .ImageFile.ShouldBe(expected);

        await ShouldLoadAsync(expected, Png, "image/png");
    }

    [Fact]
    public async Task Uploaded_image_loads_and_the_product_stores_only_its_key()
    {
        var address = (await UploadAsync(Png, "photo.png")).ImageUrl;
        address.ShouldStartWith($"{fixture.PublicBase}/products/photo_");
        await ShouldLoadAsync(address, Png, "image/png");

        using var response = await _api.PostAsJsonAsync($"{Api}/CreateProduct", NewProduct(address));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var created = (await response.Content.ReadFromJsonAsync<ProductResponse>())!;

        created.ImageFile.ShouldBe(address);
        (await StoredAsync(created.Id)).ShouldBe(address[(fixture.PublicBase.Length + 1)..]);
    }

    [Fact]
    public async Task Saving_an_older_product_keeps_its_image_and_a_new_image_replaces_it()
    {
        var key = await StoreAsync();
        var product = await InsertAsync($"http://localstack:4566/{ImageFixture.Bucket}/{key}");

        // The admin app sends back the address from the answer.
        var oldAddress = (await GetAsync(product.Id)).ImageFile;
        await UpdateAsync(product, oldAddress);
        (await StoredAsync(product.Id)).ShouldBe(key);
        await ShouldLoadAsync(oldAddress, Png, "image/png");

        var newAddress = (await UploadAsync(Png, "new.png")).ImageUrl;
        await UpdateAsync(product, newAddress);
        await ShouldLoadAsync(newAddress, Png, "image/png");
        (await fixture.Browser.GetAsync(oldAddress)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        (await _api.DeleteAsync($"{Api}/{product.Id}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await fixture.Browser.GetAsync(newAddress)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Image_of_another_host_is_refused_and_never_answered()
    {
        const string foreign = "https://other.example/tracker.png";
        var product = await InsertAsync(foreign);
        (await GetAsync(product.Id)).ImageFile.ShouldBeEmpty();

        var request = NewProduct(foreign);
        (await _api.PostAsJsonAsync($"{Api}/CreateProduct", request)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await fixture.Database.Products.CountDocumentsAsync(p => p.Name == request.Name)).ShouldBe(0);

        var key = await StoreAsync();
        await UpdateAsync(product, key);
        (await _api.PutAsJsonAsync($"{Api}/UpdateProduct", Update(product, foreign))).StatusCode
            .ShouldBe(HttpStatusCode.BadRequest);
        (await StoredAsync(product.Id)).ShouldBe(key);
    }

    [Fact]
    public async Task Migration_skips_an_image_that_the_bucket_has()
    {
        var product = await InsertAsync($"http://localstack:4566/{ImageFixture.Bucket}/{await StoreAsync()}");
        var missing = await InsertAsync("products/missing.png");

        using var response = await _api.PostAsync("/api/v1/Admin/MigrateImagesToS3", null);
        var details = (await response.Content.ReadFromJsonAsync<MigrationReport>())!.Details;

        details.Single(d => d.ProductId == product.Id).Status.ShouldBe("Skipped");
        // The bucket does not have it and there is no local file.
        details.Single(d => d.ProductId == missing.Id).Status.ShouldBe("Failed");
    }

    public static TheoryData<byte[], string, string> Images => new()
    {
        { Png, "a.png", "image/png" }, { Jpeg, "a.jpeg", "image/jpeg" }, { WebP, "a.webp", "image/webp" },
        // A wrong extension is corrected.
        { Jpeg, "a.png", "image/jpeg" }
    };

    [Theory]
    [MemberData(nameof(Images))]
    public async Task Stored_type_comes_from_the_content(byte[] content, string name, string type)
    {
        var address = (await UploadAsync(content, name, "text/html")).ImageUrl;

        Path.GetExtension(address).ShouldBe(type switch { "image/jpeg" => ".jpg", "image/webp" => ".webp", _ => ".png" });
        await ShouldLoadAsync(address, content, type);
    }

    public static TheoryData<byte[], string> NotImages => new()
    {
        { Encoding.UTF8.GetBytes(Svg), "a.svg" },
        { Encoding.UTF8.GetBytes(Svg), "a.png" },
        { "<html><script>alert(1)</script></html>"u8.ToArray(), "a.jpg" },
        { "GIF89a_____________"u8.ToArray(), "a.png" },
        { "RIFF____WAVEfmt ____"u8.ToArray(), "a.webp" },
        { Png[..8], "a.png" },
        { Png, "a.svg" }
    };

    [Theory]
    [MemberData(nameof(NotImages))]
    public async Task Other_content_is_refused_and_not_stored(byte[] content, string name)
    {
        var before = await ObjectCountAsync();

        using var response = await PostFileAsync(content, name, "image/png");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ObjectCountAsync()).ShouldBe(before);
    }

    [Fact]
    public async Task Too_large_request_is_refused_before_the_body_is_sent() =>
        (await StatusLineAsync("Content-Length: 6000000", [])).ShouldBe("HTTP/1.1 413 Payload Too Large");

    [Fact]
    public async Task Server_stops_reading_a_request_without_a_length_at_the_limit()
    {
        var before = await ObjectCountAsync();
        const int size = 5 * 1024 * 1024 + 128 * 1024;
        byte[] start = [.. "--x\r\nContent-Disposition: form-data; name=\"imageFile\"; filename=\"a.png\"\r\n\r\n"u8, .. Png];

        // One chunk above the limit, and no end of the request.
        var line = await StatusLineAsync("Transfer-Encoding: chunked",
            [.. Encoding.ASCII.GetBytes($"{size:x}\r\n"), .. start, .. new byte[size - start.Length]]);

        line.ShouldBeOneOf("HTTP/1.1 400 Bad Request", "HTTP/1.1 413 Payload Too Large");
        (await ObjectCountAsync()).ShouldBe(before);
    }

    [Theory]
    [InlineData("")]
    [InlineData("localhost:4566/ecommerce-product-images")]
    [InlineData("http://localhost:4566/ecommerce-product-images?x=1")]
    public async Task Catalog_does_not_start_with_LocalStack_and_no_usable_public_address(string publicBase)
    {
        await using var host = fixture.NewHost(publicBase);

        Should.Throw<OptionsValidationException>(() => host.CreateClient()).Message.ShouldContain("PublicBaseUrl");
    }

    private sealed record Page(List<ProductResponse> Data);

    /// <summary>Sends an unfinished upload. A server that waits for the rest gives no answer.</summary>
    private async Task<string?> StatusLineAsync(string lengthHeader, byte[] body)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(_api.BaseAddress!.Host, _api.BaseAddress.Port);
        await using var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"POST {Api}/UploadProductImage HTTP/1.1\r\nHost: localhost\r\n" +
            $"Content-Type: multipart/form-data; boundary=x\r\n{lengthHeader}\r\n\r\n"));
        await stream.WriteAsync(body);
        return await new StreamReader(stream).ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private async Task ShouldLoadAsync(string address, byte[] content, string type)
    {
        using var response = await fixture.Browser.GetAsync(address);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, address);
        response.Content.Headers.ContentType!.MediaType.ShouldBe(type);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(content);
    }

    private async Task<ProductResponse> GetAsync(string id) =>
        (await _api.GetFromJsonAsync<ProductResponse>($"{Api}/GetProductById/{id}"))!;

    private async Task<string> StoredAsync(string id) =>
        (await fixture.Database.Products.Find(p => p.Id == id).SingleAsync()).ImageFile;

    private async Task<string> StoreAsync()
    {
        var key = $"products/{Guid.NewGuid():N}.png";
        await fixture.Storage.PutObjectAsync(new PutObjectRequest
        {
            BucketName = ImageFixture.Bucket, Key = key, InputStream = new MemoryStream(Png), ContentType = "image/png"
        });
        return key;
    }

    private async Task<int> ObjectCountAsync() => (await fixture.Storage.ListObjectsV2Async(
        new ListObjectsV2Request { BucketName = ImageFixture.Bucket })).S3Objects?.Count ?? 0;

    private async Task<Product> InsertAsync(string image)
    {
        var name = $"p{Guid.NewGuid():N}";
        var product = new Product
        {
            Name = name, Summary = "s", Description = "d", ImageFile = image, Price = 1,
            Brands = new ProductBrand { Name = $"b{name}" }, Types = new ProductType { Name = "Laptop" }
        };
        await fixture.Database.Products.InsertOneAsync(product);
        return product;
    }

    private static CreateProductCommand NewProduct(string image) => new()
    {
        Name = $"p{Guid.NewGuid():N}", Summary = "s", Description = "d", ImageFile = image, Price = 1,
        Brands = new ProductBrand { Id = "602d2149e773f2a3990b47f5", Name = "ASUS" },
        Types = new ProductType { Id = "602d2149e773f2a3990b47f5", Name = "Laptop" }
    };

    private static UpdateProductCommand Update(Product product, string image) => new()
    {
        Id = product.Id, Name = product.Name, Summary = "s", Description = "d", ImageFile = image, Price = 1,
        Brands = new ProductBrand { Id = "602d2149e773f2a3990b47f5", Name = "ASUS" },
        Types = new ProductType { Id = "602d2149e773f2a3990b47f5", Name = "Laptop" }
    };

    private async Task UpdateAsync(Product product, string image)
    {
        using var response = await _api.PutAsJsonAsync($"{Api}/UpdateProduct", Update(product, image));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<bool>()).ShouldBeTrue();
    }

    private static MultipartFormDataContent File(byte[] content, string name, string type)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(type);
        return new MultipartFormDataContent { { file, "imageFile", name } };
    }

    private async Task<HttpResponseMessage> PostFileAsync(byte[] content, string name, string type)
    {
        using var form = File(content, name, type);
        return await _api.PostAsync($"{Api}/UploadProductImage", form);
    }

    private async Task<ImageUploadResponse> UploadAsync(byte[] content, string name, string type = "image/png")
    {
        using var response = await PostFileAsync(content, name, type);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ImageUploadResponse>())!;
    }
}
