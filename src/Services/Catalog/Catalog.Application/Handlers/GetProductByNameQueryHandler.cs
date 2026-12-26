using Catalog.Application.Mappers;
using Catalog.Application.Queries;
using Catalog.Application.Responses;
using Catalog.Core.Repositories;
using Catalog.Core.Services;
using Common.Mediator;

namespace Catalog.Application.Handlers;

public class GetProductByNameQueryHandler : IRequestHandler<GetProductByNameQuery, IList<ProductResponse>>
{
    private readonly IProductRepository _productRepository;
    private readonly IImageAddresses _images;

    public GetProductByNameQueryHandler(IProductRepository productRepository, IImageAddresses images)
    {
        _productRepository = productRepository;
        _images = images;
    }

    public async Task<IList<ProductResponse>> Handle(GetProductByNameQuery request, CancellationToken cancellationToken)
    {
        var productList = await _productRepository.GetProductsByName(request.Name);
        var productResponseList = ProductMapper.Instance.ToProductResponseList(productList, _images);
        return productResponseList;
    }
}