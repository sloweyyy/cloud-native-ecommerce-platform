using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using ServiceLogging = Common.Logging.Logging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Common.Api.Tests;

/// <summary>The real logger of the services, with an HTTP server in place of Elasticsearch.</summary>
public class ElasticsearchLogTests
{
    private static readonly string Password = Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Log_line_has_the_documented_fields_and_no_password()
    {
        var requests = new ConcurrentQueue<(string Path, string? Authorization, string Body)>();
        await using var elastic = await StartElasticAsync(requests);
        var address = new UriBuilder(elastic.Urls.First()) { UserName = "elastic", Password = Password };

        using (var host = BuildHost(address.Uri.AbsoluteUri))
        {
            await host.StartAsync();
            var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Tests.Checkout");
            using (logger.BeginScope("Consuming {correlationId}", "checkout-1"))
                logger.LogError(new SaveException(), "Order {OrderId} failed", 42);
            await host.StopAsync();
        }

        var bulk = requests.Where(request => request.Path.EndsWith("/_bulk")).ToList();
        bulk.ShouldNotBeEmpty();
        bulk.ShouldAllBe(request => request.Path == "/logs-ecommerce-default/_bulk");
        // The login of the address is used, and it is nowhere in the logs.
        bulk.ShouldAllBe(request => request.Authorization ==
            "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"elastic:{Password}")));
        bulk.ShouldAllBe(request => !request.Body.Contains(Password));

        var line = bulk.SelectMany(request => request.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            .Select(json => JsonNode.Parse(json)!)
            .Single(json => (string?)json["message"] == "Order 42 failed");
        line["@timestamp"].ShouldNotBeNull();
        ((string?)line["fields"]!["ApplicationName"]).ShouldBe("Orders.Test");
        ((string?)line["fields"]!["EnvironmentName"]).ShouldBe("Production");
        ((string?)line["fields"]!["correlationId"]).ShouldBe("checkout-1");
        ((string?)line["service"]!["name"]).ShouldBe("Orders.Test");
        ((string?)line["log.level"]).ShouldBe("Error");
        ((string?)line["error"]!["message"]).ShouldBe("boom");
        ((string?)line["error"]!["type"]).ShouldBe(typeof(SaveException).FullName);
        ((string?)line["log"]!["logger"]).ShouldBe("Tests.Checkout");
        ((string?)line["labels"]!["MessageTemplate"]).ShouldBe("Order {OrderId} failed");
        ((int?)line["metadata"]!["OrderId"]).ShouldBe(42);
        line["user"].ShouldBeNull();
        // The failed entities of a database error hold the data of a customer.
        bulk.ShouldAllBe(request => !request.Body.Contains(SaveException.CustomerData));
    }

    [Fact]
    public async Task Service_starts_logs_and_stops_without_Elasticsearch()
    {
        // Nothing listens on port 1.
        var elapsed = Stopwatch.StartNew();
        using (var host = BuildHost("http://127.0.0.1:1"))
        {
            await host.StartAsync();
            elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
            var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Tests");
            // More than the buffer holds: a full buffer must not block the service.
            for (var i = 0; i < 20_000; i++) logger.LogInformation("Line {Number}", i);
            elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
            await host.StopAsync();
        }

        // Kubernetes kills a pod 30 seconds after SIGTERM.
        elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Lines_from_an_outage_arrive_when_Elasticsearch_is_back()
    {
        int port;
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
        }

        var requests = new ConcurrentQueue<(string Path, string? Authorization, string Body)>();
        using var host = BuildHost($"http://127.0.0.1:{port}");
        await host.StartAsync();
        host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Tests").LogInformation("Written in the outage");
        // The sink sends a batch after 5 seconds. Let it fail first with no connection.
        await Task.Delay(TimeSpan.FromSeconds(7));
        // Then let it fail with 503, as Elasticsearch answers while it starts.
        await using var elastic = await StartElasticAsync(requests, port, unavailable: 1);

        bool Arrived() => requests.Any(request => request.Body.Contains("Written in the outage"));
        for (var i = 0; i < 200 && !Arrived(); i++) await Task.Delay(100);
        Arrived().ShouldBeTrue();
        requests.Count(request => request.Body.Contains("Written in the outage")).ShouldBe(1);
        await host.StopAsync();
    }

    private static IHost BuildHost(string elasticsearch)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = "Orders.Test", EnvironmentName = "Production"
        });
        builder.Configuration["ElasticConfiguration:Uri"] = elasticsearch;
        builder.Services.AddSerilog(configuration => ServiceLogging.ConfigureLogger(
            new HostBuilderContext(new Dictionary<object, object>())
            {
                HostingEnvironment = builder.Environment, Configuration = builder.Configuration
            }, configuration));
        return builder.Build();
    }

    private static async Task<WebApplication> StartElasticAsync(
        ConcurrentQueue<(string, string?, string)> requests, int port = 0, int unavailable = 0)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.Logging.ClearProviders();
        // The sink sends its lines compressed.
        builder.Services.AddRequestDecompression();
        var app = builder.Build();
        app.UseRequestDecompression();
        app.Run(async context =>
        {
            if (Interlocked.Decrement(ref unavailable) >= 0)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            using var reader = new StreamReader(context.Request.Body);
            requests.Enqueue((context.Request.Path, context.Request.Headers.Authorization, await reader.ReadToEndAsync()));
            context.Response.Headers["X-Elastic-Product"] = "Elasticsearch";
            context.Response.ContentType = "application/vnd.elasticsearch+json;compatible-with=8";
            await context.Response.WriteAsync("""{"took":1,"errors":false,"items":[]}""");
        });
        await app.StartAsync();
        return app;
    }

    private sealed class SaveException() : Exception("boom")
    {
        public const string CustomerData = "customer@example.com";

        public string[] Entries { get; } = [CustomerData];
    }
}
