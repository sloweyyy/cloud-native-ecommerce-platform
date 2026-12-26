using System.Diagnostics;
using System.Net;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Authentication.IntegrationTests;

/// <summary>
/// The real hosts as process 1 of a container, as in Compose and Kubernetes. Only there, .NET
/// does not end by itself after an unhandled exception.
/// </summary>
public class ProcessExitTests
{
    private const string Catalog = "Services/Catalog/Catalog.API";
    private const string Basket = "Services/Basket/Basket.API";
    private const string Discount = "Services/Discount/Discount.API";
    private const string Ordering = "Services/Ordering/Ordering.API";
    private const string Gateway = "ApiGateways/Ocelot.ApiGateway";

    private const string Secret = "S3cret";
    private const string NoElastic = "ElasticConfiguration__Uri=";
    private const string PortInUse = "ASPNETCORE_URLS=http://+:8080;http://+:8080";
    private static readonly string[] SignIn =
    [
        NoElastic, $"EventBusSettings__HostAddress=amqp://user:{Secret}@127.0.0.1:1",
        "Authentication__Schemes__Bearer__Authority=https://login.example/realm",
        "Authentication__Schemes__Bearer__ValidAudiences__0=api"
    ];
    private static readonly string[] BasketSettings =
    [
        .. SignIn, "GrpcSettings__DiscountUrl=http://discount.example", "CatalogSettings__CatalogUrl=http://catalog.example",
        // This address never answers.
        "CacheSettings__ConnectionString=192.0.2.1:6379,abortConnect=false"
    ];

    public static TheoryData<string, string[], string> Failures => new()
    {
        // A missing setting. Compose and Kubernetes replace the placeholder in appsettings.json.
        { Catalog, [], "AmazonClientException" },
        { Basket, [], "Logging.cs" },
        { Discount, [], "Logging.cs" },
        { Ordering, [], "Logging.cs" },
        { Basket, [NoElastic], "Authentication:Schemes:Bearer:Authority is missing" },
        // A used port.
        { Gateway, [PortInUse], "address already in use" },
        { Basket, [.. BasketSettings, PortInUse], "address already in use" },
        // A wrong AWS region.
        { Catalog, [.. SignIn, "AWS__S3__Region=bad region"], "'bad region'" },
        // A failed migration. The message of the driver would show the connection string.
        { Catalog, [.. SignIn, "AWS__S3__Region=us-east-1", $"DatabaseSettings__ConnectionString=mongodb://admin:{Secret}@bad host@x:y/"], "MongoConfigurationException" },
        { Discount, [.. SignIn, $"DatabaseSettings__ConnectionString=Server=x;Nonsense={Secret}"], "ArgumentException" },
        { Ordering, [.. SignIn, $"ConnectionStrings__OrderingConnectionString=Server=x;Nonsense={Secret}"], "ArgumentException" }
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Failed_start_ends_the_process_with_a_clear_message(string host, string[] settings, string cause)
    {
        await using var container = await StartAsync(host, settings);
        var elapsed = Stopwatch.StartNew();
        await RunAsync(container);

        (await container.GetExitCodeAsync().WaitAsync(TimeSpan.FromSeconds(30))).ShouldBe(1);

        elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20));
        var (output, errors) = await container.GetLogsAsync(timestampsEnabled: false);
        errors.Split('\n').Where(line => line.StartsWith("The service stops with exit code 1"))
            .ShouldHaveSingleItem().ShouldContain(cause);
        (output + errors).ShouldNotContain(Secret);
    }

    [Fact]
    public async Task Sigterm_finishes_the_request_in_progress()
    {
        await using var container = await StartAsync(Basket, [.. BasketSettings, "ASPNETCORE_URLS=http://+:8080"]);
        await RunAsync(container);
        using var client = new HttpClient
        {
            BaseAddress = new Uri($"http://{container.Hostname}:{container.GetMappedPublicPort(8080)}")
        };
        await WaitForLiveAsync(client);

        // It waits about two seconds for Redis.
        var request = client.GetAsync("/health/ready");
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        request.IsCompleted.ShouldBeFalse();
        await container.ExecAsync(["sh", "-c", "kill -TERM 1"]);

        using var response = await request;
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await container.GetExitCodeAsync().WaitAsync(TimeSpan.FromSeconds(30))).ShouldBe(0);
    }

    private static async Task<IContainer> StartAsync(string host, string[] settings)
    {
        // tests/integration/<project>/bin/<configuration>/net10.0
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var root = output.Parent!.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        var app = new DirectoryInfo(Path.Combine(root, "src", host, "bin", output.Parent.Name, output.Name));

        var builder = new ContainerBuilder("mcr.microsoft.com/dotnet/aspnet:10.0")
            .WithResourceMapping(app, "/app")
            .WithWorkingDirectory("/app")
            .WithPortBinding(8080, true)
            // "exec" makes the host process 1. The file starts it, so a fast exit is not missed.
            .WithEntrypoint("sh", "-c", $"until [ -f /tmp/run ]; do sleep 0.1; done; exec dotnet {Path.GetFileName(host)}.dll");
        foreach (var setting in settings)
        {
            var parts = setting.Split('=', 2);
            builder = builder.WithEnvironment(parts[0], parts[1]);
        }

        var container = builder.Build();
        await container.StartAsync();
        return container;
    }

    private static Task RunAsync(IContainer container) => container.ExecAsync(["touch", "/tmp/run"]);

    private static async Task WaitForLiveAsync(HttpClient client)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var response = await client.GetAsync("/health/live");
                if (response.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) when (attempt < 100)
            {
            }

            await Task.Delay(200);
        }
    }
}
