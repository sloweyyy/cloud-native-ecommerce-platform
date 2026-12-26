using Catalog.Application.Handlers;
using Catalog.Application.Queries;
using Catalog.Core.Entities;
using Catalog.Core.Repositories;
using Catalog.Core.Services;
using Common.Exceptions;

namespace Catalog.Application.Tests;

public class GetProductByIdQueryHandlerTests
{
    private readonly IProductRepository _repository = Substitute.For<IProductRepository>();
    private readonly IImageAddresses _images = Substitute.For<IImageAddresses>();

    [Fact]
    public async Task Missing_product_throws_NotFoundException()
    {
        _repository.GetProduct("6563e3d5f0a1b2c3d4e5f6a7").Returns((Product)null!);
        var handler = new GetProductByIdQueryHandler(_repository, _images);

        var ex = await Should.ThrowAsync<NotFoundException>(
            () => handler.Handle(new GetProductByIdQuery("6563e3d5f0a1b2c3d4e5f6a7"), CancellationToken.None));

        ex.Message.ShouldContain("6563e3d5f0a1b2c3d4e5f6a7");
    }

    [Fact]
    public async Task Existing_product_is_mapped_to_response()
    {
        var product = new Product
        {
            Id = "6563e3d5f0a1b2c3d4e5f6a7",
            Name = "Adidas Quick Force Indoor Badminton Shoes",
            Price = 150m,
            ImageFile = "products/shoe.png",
            Brands = new ProductBrand { Id = "b1", Name = "Adidas" },
            Types = new ProductType { Id = "t1", Name = "Shoes" },
        };
        _repository.GetProduct(product.Id).Returns(product);
        _images.PublicUrl("products/shoe.png").Returns("https://images.example/products/shoe.png");
        var handler = new GetProductByIdQueryHandler(_repository, _images);

        var response = await handler.Handle(new GetProductByIdQuery(product.Id), CancellationToken.None);

        response.Id.ShouldBe(product.Id);
        response.Name.ShouldBe(product.Name);
        response.Price.ShouldBe(150m);
        response.ImageFile.ShouldBe("https://images.example/products/shoe.png");
    }
}
