using Catalog.Application.Mappers;
using Catalog.Application.Queries;
using Catalog.Application.Responses;
using Catalog.Core.Entities;
using Catalog.Core.Repositories;
using Catalog.Core.Services;
using Common.Exceptions;
using Common.Mediator;

namespace Catalog.Application.Handlers;

public class GetProductByIdQueryHandler : IRequestHandler<GetProductByIdQuery, ProductResponse>
{
    private readonly IProductRepository _productRepository;
    private readonly IImageAddresses _images;

    public GetProductByIdQueryHandler(IProductRepository productRepository, IImageAddresses images)
    {
        _productRepository = productRepository;
        _images = images;
    }

    public async Task<ProductResponse> Handle(GetProductByIdQuery request, CancellationToken cancellationToken)
    {
        var product = await _productRepository.GetProduct(request.Id);
        if (product is null)
            throw new NotFoundException(nameof(Product), request.Id);

        var productRespose = ProductMapper.Instance.ToProductResponse(product, _images);
        return productRespose;
    }
}