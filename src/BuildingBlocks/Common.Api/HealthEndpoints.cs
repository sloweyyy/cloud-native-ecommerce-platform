using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Common.Api;

/// <summary>
/// Liveness and readiness endpoints. Both return one word (Healthy or Unhealthy) and no details.
/// </summary>
public static class HealthEndpoints
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";

    /// <summary>
    /// Tag for the checks behind <see cref="ReadyPath"/>. MassTransit tags its own bus check with
    /// "ready". Do not use that value here, or a broker outage makes every service not ready.
    /// </summary>
    public const string ReadinessTag = "readiness";

    /// <summary>The Kubernetes probes time out after 3 seconds. A check must end before that.</summary>
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Adds a readiness check. Add one only for a dependency without which the service cannot
    /// serve requests. An exception or a timeout counts as not ready.
    /// </summary>
    public static IHealthChecksBuilder AddReadinessCheck(this IHealthChecksBuilder builder, string name,
        Func<IServiceProvider, CancellationToken, Task<bool>> isReady) =>
        builder.Add(new HealthCheckRegistration(name, services => new ReadinessCheck(services, isReady),
            HealthStatus.Unhealthy, [ReadinessTag], CheckTimeout));

    /// <summary>
    /// Maps both endpoints. Live runs no checks, so a dependency outage does not restart the pod.
    /// </summary>
    public static void MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
        endpoints.MapHealthChecks(ReadyPath, new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(ReadinessTag)
        }).AllowAnonymous();
    }

    /// <summary>
    /// Filter for the ASP.NET Core trace instrumentation. The probes call the health endpoints
    /// every few seconds, and those traces are not useful.
    /// </summary>
    public static bool ShouldTrace(HttpContext context) => !context.Request.Path.StartsWithSegments("/health");

    private sealed class ReadinessCheck(IServiceProvider services,
        Func<IServiceProvider, CancellationToken, Task<bool>> isReady) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            // The check must end on time also when the client library ignores the token or blocks
            // the thread. SqlClient blocks when the server name does not resolve.
            var ready = await Task.Run(() => isReady(services, cancellationToken), cancellationToken)
                .WaitAsync(cancellationToken);
            return ready ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
    }
}
