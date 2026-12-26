using Common.Mediator;
using Ordering.Application.Responses;

namespace Ordering.Application.Queries;

/// <summary>Orders of all customers, newest first. The page index is 0-based.</summary>
public record GetAllOrdersQuery(int PageIndex = 0, int PageSize = 10) : IRequest<PagedResult<OrderResponse>>;
