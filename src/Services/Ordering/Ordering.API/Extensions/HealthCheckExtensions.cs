using Common.Api;
using Ordering.Infrastructure.Data;

namespace Ordering.API.Extensions;

public static class HealthCheckExtensions
{
    /// <summary>
    /// Ready means that SQL Server answers: every request reads or writes orders. Without
    /// RabbitMQ the API still works and the consumers reconnect, so it is not checked.
    /// </summary>
    public static IServiceCollection AddOrderingHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks().AddReadinessCheck("sqlserver", (provider, cancellationToken) =>
            provider.GetRequiredService<OrderContext>().Database.CanConnectAsync(cancellationToken));
        return services;
    }
}
