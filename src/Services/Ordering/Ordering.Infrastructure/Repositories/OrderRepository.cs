using Microsoft.EntityFrameworkCore;
using Ordering.Core.Entities;
using Ordering.Core.Repositories;
using Ordering.Infrastructure.Data;

namespace Ordering.Infrastructure.Repositories;

public class OrderRepository : RepositoryBase<Order>, IOrderRepository
{
    public OrderRepository(OrderContext dbContext) : base(dbContext)
    {
    }

    public async Task<IEnumerable<Order>> GetOrdersByUserName(string userName)
    {
        var orderList = await _dbContext.Orders
            .Where(o => o.UserName == userName)
            .ToListAsync();
        // SQL Server ignores case and trailing spaces here. Two owners can differ only in case.
        return orderList.Where(o => string.Equals(o.UserName, userName, StringComparison.Ordinal)).ToList();
    }

    public async Task<PagedResult<Order>> GetPageAsync(int pageIndex, int pageSize,
        CancellationToken cancellationToken = default)
    {
        pageSize = Math.Clamp(pageSize, 1, IOrderRepository.MaxPageSize);
        // The upper bound keeps the number of skipped rows inside an int.
        pageIndex = Math.Clamp(pageIndex, 0, int.MaxValue / pageSize);

        return new PagedResult<Order>
        {
            TotalCount = await _dbContext.Orders.CountAsync(cancellationToken),
            Items = await _dbContext.Orders.AsNoTracking()
                .OrderByDescending(o => o.Id)
                .Skip(pageIndex * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken),
            PageIndex = pageIndex,
            PageSize = pageSize
        };
    }

    public Task<bool> ExistsByCorrelationIdAsync(string correlationId)
    {
        return _dbContext.Orders.AnyAsync(o => o.CorrelationId == correlationId);
    }
}