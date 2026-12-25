using Common.Api;

namespace Catalog.API.Extensions;

public static class HealthCheckExtensions
{
    /// <summary>
    /// Ready means that MongoDB answers: every request reads or writes the catalog. S3 is needed
    /// only for image upload and RabbitMQ only to publish events, so they are not checked.
    /// </summary>
    public static IServiceCollection AddCatalogHealthChecks(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddHealthChecks().AddMongoDb(
            databaseNameFactory: _ => configuration["DatabaseSettings:DatabaseName"]!,
            tags: [HealthEndpoints.ReadinessTag],
            timeout: HealthEndpoints.CheckTimeout);
        return services;
    }
}
