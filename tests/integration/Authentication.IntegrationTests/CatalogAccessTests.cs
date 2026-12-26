using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Catalog.API.Controllers;
using Catalog.Core.Entities;
using Catalog.Core.Repositories;
using Catalog.Core.Services;
using Catalog.IntegrationTests;
using EventBus.Messages.Events;
using MassTransit.Testing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using static Authentication.IntegrationTests.AccessTable;

namespace Authentication.IntegrationTests;

/// <summary>The real Catalog with MongoDB. The tests share one database. Images stay in memory.</summary>
public sealed class CatalogFixture : IAsyncLifetime
{
    private readonly MongoFixture _mongo = new();

    public TestProvider Provider { get; } = new();
    public ImageStore Images { get; } = new();
    public ServiceHost<CatalogController> Host { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_mongo.InitializeAsync(), Provider.InitializeAsync());
        Host = NewHost();
    }

    public ServiceHost<CatalogController> NewHost(string environment = "Development",
        Action<IServiceCollection>? configure = null) => new(Provider, new()
        {
            ["DatabaseSettings:ConnectionString"] = _mongo.ConnectionString,
            ["DatabaseSettings:DatabaseName"] = "CatalogDb",
            ["AWS:S3:Region"] = "us-east-1"
        }, services =>
        {
            services.AddSingleton<IImageStorageService>(Images);
            configure?.Invoke(services);
        }, environment);

    public async Task DisposeAsync()
    {
        await Host.DisposeAsync();
        await Provider.DisposeAsync();
        await _mongo.DisposeAsync();
    }
}

public sealed class ImageStore : IImageStorageService
{
    public int Uploads;

    public Task<string> UploadImageAsync(Stream imageStream, string fileName)
    {
        Interlocked.Increment(ref Uploads);
        return Task.FromResult($"products/{fileName}");
    }

    public Task<bool> DeleteImageAsync(string storedImage) => Task.FromResult(true);

    public Task<bool> ImageExistsAsync(string key) => Task.FromResult(true);
}

public class CatalogAccessTests(CatalogFixture fixture) : IClassFixture<CatalogFixture>
{
    private const string Id = "{id}";
    private const string New = "{new}";
    private const string Api = "/api/v1/Catalog";
    private readonly ServiceHost<CatalogController> _catalog = fixture.Host;

    /// <summary>Every endpoint of Catalog. A new endpoint needs a row here.</summary>
    private static readonly Dictionary<string, AccessRow> Table = new()
    {
        ["ANY /health/live"] = Public("/health/live"),
        ["ANY /health/ready"] = Public("/health/ready"),
        [$"GET {Api}/GetProductById/{{id}}"] = Public($"{Api}/GetProductById/{Id}"),
        [$"GET {Api}/GetProductByProductName/{{productName}}"] = Public($"{Api}/GetProductByProductName/before"),
        [$"GET {Api}/GetProductsByBrandName/{{brand}}"] = Public($"{Api}/GetProductsByBrandName/ASUS"),
        [$"GET {Api}/GetAllProducts"] = Public($"{Api}/GetAllProducts"),
        [$"GET {Api}/GetAllBrands"] = Public($"{Api}/GetAllBrands"),
        [$"GET {Api}/GetAllTypes"] = Public($"{Api}/GetAllTypes"),
        [$"POST {Api}/CreateBrand"] = AdminOnly($"{Api}/CreateBrand", $$"""{"name": "{{New}}"}"""),
        [$"POST {Api}/CreateType"] = AdminOnly($"{Api}/CreateType", $$"""{"name": "{{New}}"}"""),
        [$"POST {Api}/CreateProduct"] = AdminOnly($"{Api}/CreateProduct", ProductJson("")),
        [$"PUT {Api}/UpdateProduct"] = AdminOnly($"{Api}/UpdateProduct", ProductJson($"\"id\": \"{Id}\",")),
        [$"DELETE {Api}/{{id}}"] = AdminOnly($"{Api}/{Id}"),
        // The test sends a file here.
        [$"POST {Api}/UploadProductImage"] = AdminOnly($"{Api}/UploadProductImage"),
        ["POST /api/v1/Admin/MigrateImagesToS3"] = AdminOnly("/api/v1/Admin/MigrateImagesToS3")
    };

    public static TheoryData<string, Caller> Rows => AccessTable.Rows(Table.Keys);

    public static TheoryData<string> PublicPaths => [.. Table.Values
        .Where(row => row.Expected[(int)Caller.NoToken] == HttpStatusCode.OK).Select(row => row.Path)];

    [Fact]
    public void Every_endpoint_has_a_row_in_the_table() =>
        _catalog.Endpoints().ShouldBe(Table.Keys, ignoreOrder: true);

    [Fact]
    public async Task New_endpoint_without_a_rule_is_found_and_is_closed()
    {
        await using var catalog = fixture.NewHost(configure: services =>
            services.AddControllers().AddApplicationPart(typeof(ForgottenController).Assembly));

        catalog.Endpoints().Except(Table.Keys).ShouldBe(["GET /forgotten"]);
        (await catalog.StatusAsync("GET", "/forgotten", null)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task Access(string endpoint, Caller caller)
    {
        var product = await AddProductAsync();
        var before = await CountsAsync();
        var row = Table[endpoint];
        var expected = row.Expected[(int)caller];

        using HttpContent? content = endpoint.EndsWith("UploadProductImage") ? Image()
            : row.Json is null ? null
            : new StringContent(row.Json.Replace(Id, product).Replace(New, $"new-{Guid.NewGuid():N}"), null, "application/json");
        using var response = await _catalog.SendAsync(endpoint.Split(' ')[0].Replace("ANY", "GET"),
            row.Path.Replace(Id, product), fixture.Provider.Token(caller), content);
        response.StatusCode.ShouldBe(expected);

        // A refused request changes nothing.
        if ((int)expected < 400) return;
        (await CountsAsync()).ShouldBe(before);
        await using var scope = _catalog.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<IProductRepository>().GetProduct(product)).Name.ShouldBe("before");
    }

    [Theory]
    [MemberData(nameof(PublicPaths))]
    public async Task Public_endpoint_answers_a_caller_with_an_unusable_token(string path)
    {
        path = path.Replace(Id, await AddProductAsync());
        foreach (var token in new[] { fixture.Provider.Token(expiresIn: TimeSpan.FromHours(-1)), "not-a-token", "a.b.c" })
            (await _catalog.StatusAsync("GET", path, token)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void No_controller_is_public_as_a_whole()
    {
        // A public controller would also open every action that is added later, and would switch off [Authorize].
        var controllers = new[] { typeof(CatalogController), typeof(Basket.API.Controllers.BasketController), typeof(Ordering.API.Controllers.OrderController) }
            .SelectMany(type => type.Assembly.GetTypes()).Where(type => type.IsAssignableTo(typeof(ControllerBase))).ToList();

        controllers.Count.ShouldBeGreaterThanOrEqualTo(6);
        controllers.ShouldAllBe(type => !type.IsDefined(typeof(AllowAnonymousAttribute), true));
    }

    [Theory]
    [InlineData("Development", HttpStatusCode.OK, HttpStatusCode.OK)]
    [InlineData("Production", HttpStatusCode.Unauthorized, HttpStatusCode.NotFound)]
    public async Task Swagger_is_only_there_in_Development(string environment, HttpStatusCode noToken, HttpStatusCode withToken)
    {
        await using var catalog = fixture.NewHost(environment);

        (await catalog.StatusAsync("GET", "/swagger/v1/swagger.json", null)).ShouldBe(noToken);
        (await catalog.StatusAsync("GET", "/swagger/v1/swagger.json", fixture.Provider.Token(Owner))).ShouldBe(withToken);
        (await catalog.StatusAsync("GET", $"{Api}/GetAllBrands", null)).ShouldBe(HttpStatusCode.OK);
        (await catalog.StatusAsync("POST", $"{Api}/CreateBrand", null, """{"name": "x"}""")).ShouldBe(HttpStatusCode.Unauthorized);
    }

    private async Task<string> AddProductAsync()
    {
        await using var scope = _catalog.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IProductRepository>().CreateProduct(new Product
        {
            Name = "before", Summary = "s", Description = "d", ImageFile = "", Price = 10,
            Brands = new ProductBrand { Name = "ASUS" }, Types = new ProductType { Name = "Laptop" }
        })).Id;
    }

    private async Task<(int, int, int, int)> CountsAsync()
    {
        await using var scope = _catalog.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        return ((await services.GetRequiredService<IProductRepository>().GetAllProducts()).Count(),
            (await services.GetRequiredService<IBrandRepository>().GetAllBrands()).Count(),
            (await services.GetRequiredService<ITypesRepository>().GetAllTypes()).Count(), fixture.Images.Uploads);
    }

    private static MultipartFormDataContent Image()
    {
        var file = new ByteArrayContent([1, 2, 3]);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return new MultipartFormDataContent { { file, "imageFile", "image.png" } };
    }

    [Fact]
    public async Task Event_of_a_product_names_the_admin_who_changed_it()
    {
        var token = fixture.Provider.Token("catalog-admin", ["admin"]);
        using var response = await _catalog.SendAsync("POST", $"{Api}/CreateProduct", token, ProductJson(""));
        var id = (string)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["id"]!;
        (await _catalog.StatusAsync("PUT", $"{Api}/UpdateProduct", token, ProductJson($"\"id\": \"{id}\","))).ShouldBe(HttpStatusCode.OK);
        (await _catalog.StatusAsync("DELETE", $"{Api}/{id}", token)).ShouldBe(HttpStatusCode.OK);

        var events = _catalog.Services.GetRequiredService<ITestHarness>().Published.Select<ProductActivityEvent>()
            .Select(message => message.Context.Message).Where(message => message.ProductId == id).ToList();
        events.Select(message => message.ActivityType).ShouldBe(
            [ProductActivityType.Created, ProductActivityType.Updated, ProductActivityType.Deleted]);
        events.ShouldAllBe(message => message.Actor == "catalog-admin");
    }

    private static string ProductJson(string id) => $$"""
        {
          {{id}} "name": "{{New}}", "summary": "s", "description": "d", "imageFile": "", "price": 1,
          "brands": {"id": "602d2149e773f2a3990b47f5", "name": "ASUS"}, "types": {"id": "602d2149e773f2a3990b47f5", "name": "Laptop"}
        }
        """;
}
