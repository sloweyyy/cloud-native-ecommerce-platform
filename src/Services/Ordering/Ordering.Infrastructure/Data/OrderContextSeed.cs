using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Ordering.Core.Entities;

namespace Ordering.Infrastructure.Data;

public class OrderContextSeed
{
    /// <summary>The <c>sub</c> of the user "customer" in the local Keycloak realm.</summary>
    public const string LocalCustomerId = "11111111-1111-4111-8111-111111111111";

    public static async Task SeedAsync(OrderContext orderContext, ILogger<OrderContextSeed> logger,
        CancellationToken cancellationToken = default)
    {
        // Schema (including Activities) is owned by EF migrations; this only seeds data.
        if (!await orderContext.Orders.AnyAsync(cancellationToken))
        {
            orderContext.Orders.AddRange(GetOrders());
            await orderContext.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Ordering Database: {DbContext} seeded", nameof(OrderContext));
        }
    }

    private static IEnumerable<Order> GetOrders()
    {
        return new List<Order>
        {
            new()
            {
                UserName = LocalCustomerId,
                FirstName = "phuc",
                LastName = "truong",
                EmailAddress = "user@example.com",
                AddressLine = "Ho Chi Minh city",
                Country = "Vietnam",
                TotalPrice = 750,
                State = "Ho Chi Minh",
                ZipCode = "700000",
                CreatedBy = "slowey",
                PaymentMethod = 1,
                LastModifiedBy = "slowey",
                LastModifiedDate = new DateTime()
            }
        };
    }
}