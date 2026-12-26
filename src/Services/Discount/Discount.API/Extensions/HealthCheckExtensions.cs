using Common.Api;
using Npgsql;

namespace Discount.API.Extensions;

public static class HealthCheckExtensions
{
    /// <summary>Ready means that PostgreSQL answers: every call reads or writes coupons.</summary>
    public static IServiceCollection AddDiscountHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks().AddReadinessCheck("postgresql", async (provider, cancellationToken) =>
        {
            var connectionString = provider.GetRequiredService<IConfiguration>()["DatabaseSettings:ConnectionString"];
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            // An open connection can come from the pool, so ask the server too.
            await using var command = new NpgsqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(cancellationToken);
            return true;
        });
        return services;
    }
}
