using Common.Api;
using Microsoft.Extensions.Caching.Distributed;

namespace Basket.API.Extensions;

public static class HealthCheckExtensions
{
    /// <summary>
    /// Ready means that Redis answers: every request reads or writes a basket. Discount has a
    /// fallback and RabbitMQ is needed only for checkout, so they are not checked.
    /// </summary>
    public static IServiceCollection AddBasketHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks().AddReadinessCheck("redis", async (provider, cancellationToken) =>
        {
            // The key does not have to exist. A read without an error is enough.
            await provider.GetRequiredService<IDistributedCache>().GetAsync("health:ready", cancellationToken);
            return true;
        });
        return services;
    }
}
