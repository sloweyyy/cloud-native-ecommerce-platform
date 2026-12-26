using Common.Mediator;
using Ordering.Application.Mappers;
using Ordering.Application.Queries;
using Ordering.Application.Responses;
using Ordering.Core.Repositories;

namespace Ordering.Application.Handlers;

public class GetAllOrdersQueryHandler(IOrderRepository orderRepository, OrderMapper mapper)
    : IRequestHandler<GetAllOrdersQuery, Responses.PagedResult<OrderResponse>>
{
    public async Task<Responses.PagedResult<OrderResponse>> Handle(GetAllOrdersQuery request,
        CancellationToken cancellationToken)
    {
        var page = await orderRepository.GetPageAsync(request.PageIndex, request.PageSize, cancellationToken);
        return new Responses.PagedResult<OrderResponse>
        {
            Items = mapper.ToOrderResponseList(page.Items),
            TotalCount = page.TotalCount,
            PageIndex = page.PageIndex,
            PageSize = page.PageSize
        };
    }
}
