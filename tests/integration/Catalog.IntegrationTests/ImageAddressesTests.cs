using Catalog.Infrastructure.Services;
using Common.Exceptions;
using Microsoft.Extensions.Options;

namespace Catalog.IntegrationTests;

public class ImageAddressesTests
{
    private const string Public = "http://localhost:4566/ecommerce-product-images";

    private static ImageAddresses Create(string? publicBaseUrl = Public) => new(Options.Create(new AwsS3Settings
    {
        BucketName = "ecommerce-product-images", Region = "us-east-1", PublicBaseUrl = publicBaseUrl
    }));

    [Theory]
    [InlineData("products/a.png")]
    [InlineData("http://localstack:4566/ecommerce-product-images/products/a.png")]
    [InlineData("http://eshopping-localstack:4566/ecommerce-product-images/products/a.png")]
    [InlineData("http://localhost:4566/ecommerce-product-images/products/a.png")]
    [InlineData("https://ecommerce-product-images-083919813794.s3.us-east-1.amazonaws.com/products/a.png")]
    [InlineData("https://s3.us-east-1.amazonaws.com/another-bucket/products/a.png")]
    [InlineData("https://other.example/products/a.png")]
    public void Every_stored_form_gives_the_public_address(string stored) =>
        Create().PublicUrl(stored).ShouldBe($"{Public}/products/a.png");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://other.example/a.png")]
    [InlineData("//other.example/products/a.png")]
    [InlineData("/products/a.png")]
    [InlineData("javascript:alert(1)")]
    [InlineData("products/")]
    [InlineData("products/../../a.png")]
    [InlineData("products/..\\a.png")]
    [InlineData("http://localstack:4566/ecommerce-product-images/products/%2e%2e/%2e%2e/a.png")]
    public void Unusable_stored_value_gives_no_address(string? stored) =>
        Create().PublicUrl(stored).ShouldBeEmpty();

    [Fact]
    public void Special_characters_are_escaped_once()
    {
        const string address = $"{Public}/products/%C4%91%C3%A8n%20%25.png";
        var images = Create();

        images.PublicUrl("products/đèn %.png").ShouldBe(address);
        images.PublicUrl(address).ShouldBe(address);
        images.KeyFromRequest(address).ShouldBe("products/đèn %.png");
    }

    [Fact]
    public void Without_a_public_address_the_AWS_address_of_the_bucket_is_used()
    {
        foreach (var empty in new[] { null, "" })
            Create(empty).PublicUrl("products/a.png")
                .ShouldBe("https://ecommerce-product-images.s3.us-east-1.amazonaws.com/products/a.png");
    }

    [Theory]
    [InlineData($"{Public}/products/a.png")]
    [InlineData("products/a.png")]
    public void Client_can_send_a_public_address_or_a_key(string image) =>
        Create().KeyFromRequest(image).ShouldBe("products/a.png");

    [Theory]
    [InlineData("https://other.example/products/a.png")]
    [InlineData("http://localhost:4566.other.example/ecommerce-product-images/products/a.png")]
    [InlineData("http://localhost:4566@other.example/ecommerce-product-images/products/a.png")]
    [InlineData($"{Public}.other.example/products/a.png")]
    [InlineData($"{Public}/products/../../a.png")]
    [InlineData($"{Public}/products/%2e%2e/a.png")]
    [InlineData($"{Public}/products/a.png?x=1")]
    [InlineData("//other.example/products/a.png")]
    [InlineData("javascript:alert(1)")]
    public void Client_cannot_send_another_address(string image) =>
        Should.Throw<BadRequestException>(() => Create().KeyFromRequest(image));
}
