using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Tests.Shared;

namespace Common.Api.Tests;

public class HealthEndpointsTests
{
    [Fact]
    public async Task Without_checks_both_endpoints_return_200()
    {
        await using var app = await HealthTestApp.StartAsync(services => services.AddHealthChecks());

        (await app.LiveAsync()).ShouldBe(HttpStatusCode.OK);
        (await app.ReadyAsync()).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ready_follows_the_dependency_and_live_does_not()
    {
        var up = false;
        await using var app = await HealthTestApp.StartAsync(services => services.AddHealthChecks()
            .AddReadinessCheck("dependency", (_, _) => Task.FromResult(up)));

        (await app.ReadyAsync()).ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await app.LiveAsync()).ShouldBe(HttpStatusCode.OK);

        up = true;
        (await app.ReadyAsync()).ShouldBe(HttpStatusCode.OK);
        (await app.LiveAsync()).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Response_has_no_exception_text()
    {
        await using var app = await HealthTestApp.StartAsync(services => services.AddHealthChecks()
            .AddReadinessCheck("dependency", (_, _) => throw new InvalidOperationException("Password=secret")));

        (await app.ReadyAsync()).ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await app.ReadyBodyAsync()).ShouldBe("Unhealthy");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_check_that_hangs_ends_before_the_probe_timeout(bool blocksThread)
    {
        // The check ignores the cancellation token, like some client libraries do.
        await using var app = await HealthTestApp.StartAsync(services => services.AddHealthChecks()
            .AddReadinessCheck("dependency", async (_, _) =>
            {
                if (blocksThread) Thread.Sleep(TimeSpan.FromSeconds(10));
                else await Task.Delay(TimeSpan.FromSeconds(10));
                return true;
            }));

        var watch = Stopwatch.StartNew();
        (await app.ReadyAsync()).ShouldBe(HttpStatusCode.ServiceUnavailable);
        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Ready_ignores_checks_from_libraries()
    {
        // MassTransit registers its bus check with these tags.
        await using var app = await HealthTestApp.StartAsync(services => services.AddHealthChecks()
            .AddCheck("masstransit-bus", () => HealthCheckResult.Unhealthy(), ["ready", "masstransit"]));

        (await app.ReadyAsync()).ShouldBe(HttpStatusCode.OK);
        (await app.LiveAsync()).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Health_requests_are_not_traced()
    {
        var traces = new TraceCollector();
        await using (var app = await HealthTestApp.StartAsync(services =>
                     {
                         services.AddHealthChecks();
                         services.AddOpenTelemetry().WithTracing(tracing => tracing
                             .AddAspNetCoreInstrumentation(options => options.Filter = HealthEndpoints.ShouldTrace)
                             .AddProcessor(traces));
                     }))
        {
            await app.LiveAsync();
            await app.ReadyAsync();
            await app.GetAsync("/healthy-products");
        }

        traces.Paths.ShouldBe(["/healthy-products"]);
    }

    private sealed class TraceCollector : BaseProcessor<Activity>
    {
        public ConcurrentQueue<string?> Paths { get; } = new();

        public override void OnEnd(Activity activity) => Paths.Enqueue(activity.GetTagItem("url.path") as string);
    }

    [Theory]
    [InlineData("ocelot.Development.json")]
    [InlineData("ocelot.k8s.json")]
    public void Health_paths_do_not_hide_a_gateway_route(string file)
    {
        // The files have comments and trailing commas.
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        using var config = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ocelot", file)), options);
        var firstSegments = config.RootElement.GetProperty("Routes").EnumerateArray()
            .Select(route => route.GetProperty("UpstreamPathTemplate").GetString()!.Trim('/').Split('/')[0])
            .ToList();

        firstSegments.ShouldNotBeEmpty();
        firstSegments.ShouldAllBe(segment =>
            !segment.StartsWith('{') && !segment.Equals("health", StringComparison.OrdinalIgnoreCase));
    }
}
