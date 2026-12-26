using Catalog.Application.Mappers;
using Catalog.Application.Queries;
using Catalog.Application.Responses;
using Catalog.Core.Repositories;
using Catalog.Core.Services;
using Catalog.Core.Specs;
using Common.Mediator;

namespace Catalog.Application.Handlers;

public class GetAllProductsHandler : IRequestHandler<GetAllProductsQuery, Pagination<ProductResponse>>
{
    private readonly IProductRepository _productRepository;
    private readonly IImageAddresses _images;

    public GetAllProductsHandler(IProductRepository productRepository, IImageAddresses images)
    {
        _productRepository = productRepository;
        _images = images;
    }

    public async Task<Pagination<ProductResponse>> Handle(GetAllProductsQuery request,
        CancellationToken cancellationToken)
    {
        var productList = await _productRepository.GetProducts(request.CatalogSpecParams);
        var productResposeList = ProductMapper.Instance.ToProductResponsePagination(productList, _images);
        return productResposeList;
    }
}