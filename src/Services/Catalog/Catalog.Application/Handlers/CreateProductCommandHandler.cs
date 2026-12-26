using Catalog.Application.Commands;
using Catalog.Application.Mappers;
using Catalog.Application.Responses;
using Catalog.Core.Entities;
using Catalog.Core.Repositories;
using Catalog.Core.Services;
using Common.Mediator;

namespace Catalog.Application.Handlers;

public class CreateProductCommandHandler : IRequestHandler<CreateProductCommand, ProductResponse>
{
    private readonly IProductRepository _productRepository;
    private readonly IImageAddresses _images;

    public CreateProductCommandHandler(IProductRepository productRepository, IImageAddresses images)
    {
        _productRepository = productRepository;
        _images = images;
    }

    public async Task<ProductResponse> Handle(CreateProductCommand request, CancellationToken cancellationToken)
    {
        var productEntity = ProductMapper.Instance.ToProduct(request);
        if (productEntity is null)
            throw new ApplicationException("There is an issue with mapping while creating new product");
        productEntity.ImageFile = _images.KeyFromRequest(request.ImageFile);
        var newProduct = await _productRepository.CreateProduct(productEntity);
        var productResponse = ProductMapper.Instance.ToProductResponse(newProduct, _images);
        return productResponse;
    }
}