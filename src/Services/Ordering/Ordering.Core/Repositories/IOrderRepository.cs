using Ordering.Core.Entities;

namespace Ordering.Core.Repositories;

public interface IOrderRepository : IAsyncRepository<Order>
{
    /// <summary>Upper bound for <c>pageSize</c> in <see cref="GetPageAsync"/>.</summary>
    const int MaxPageSize = 100;

    /// <summary>The user name must match exactly, with upper and lower case.</summary>
    Task<IEnumerable<Order>> GetOrdersByUserName(string userName);

    /// <summary>Orders of all customers, newest first. <paramref name="pageIndex"/> is 0-based.</summary>
    Task<PagedResult<Order>> GetPageAsync(int pageIndex, int pageSize, CancellationToken cancellationToken = default);
    Task<bool> ExistsByCorrelationIdAsync(string correlationId);
}