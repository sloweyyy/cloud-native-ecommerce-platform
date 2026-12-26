using System.Security.Claims;
using Amazon.S3;
using Catalog.API.Controllers;
using Catalog.Infrastructure.Data;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using MassTransit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Catalog.IntegrationTests;

/// <summary>The real Catalog on a real port, with MongoDB and LocalStack.</summary>
public sealed class ImageFixture : IAsyncLifetime
{
    public const string Bucket = "ecommerce-product-images";

    private readonly MongoFixture _mongo = new();
    private readonly IContainer _localStack = new ContainerBuilder("localstack/localstack:3.8")
        .WithEnvironment("SERVICES", "s3")
        .WithPortBinding(4566, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request =>
            request.ForPort(4566).ForPath("/_localstack/health")))
        .Build();

    private string S3 => $"http://{_localStack.Hostname}:{_localStack.GetMappedPublicPort(4566)}";

    public string PublicBase => $"{S3}/{Bucket}";
    public CatalogHost Host { get; private set; } = null!;

    /// <summary>The browser: it knows only the addresses in the answers of the API.</summary>
    public HttpClient Browser { get; } = new();

    public IAmazonS3 Storage => Host.Services.GetRequiredService<IAmazonS3>();
    public ICatalogContext Database => Host.Services.GetRequiredService<ICatalogContext>();

    public async Task InitializeAsync()
    {
        // The test keys of LocalStack, as in Compose.
        Environment.SetEnvironmentVariable("AWS_ACCESS_KEY_ID", "test");
        Environment.SetEnvironmentVariable("AWS_SECRET_ACCESS_KEY", "test");

        await Task.WhenAll(_mongo.InitializeAsync(), _localStack.StartAsync());
        Host = NewHost(PublicBase);
        Host.UseKestrel(0);
        Host.StartServer();
        await Storage.PutBucketAsync(Bucket);
    }

    public CatalogHost NewHost(string publicBase) => new(new()
    {
        ["DatabaseSettings:ConnectionString"] = _mongo.ConnectionString,
        ["DatabaseSettings:DatabaseName"] = "CatalogDb",
        ["ElasticConfiguration:Uri"] = "",
        ["EventBusSettings:HostAddress"] = "amqp://localhost",
        ["Authentication:Schemes:Bearer:Authority"] = "http://localhost:8180/realms/ecommerce",
        ["Authentication:Schemes:Bearer:RequireHttpsMetadata"] = "false",
        ["Authentication:Schemes:Bearer:ValidAudiences:0"] = "ecommerce-api",
        ["USE_LOCALSTACK"] = "true",
        ["AWS_ENDPOINT_URL"] = S3,
        ["AWS:S3:PublicBaseUrl"] = publicBase
    });

    public async Task DisposeAsync()
    {
        Browser.Dispose();
        if (Host is not null) await Host.DisposeAsync();
        await _localStack.DisposeAsync();
        await _mongo.DisposeAsync();
    }
}

public sealed class CatalogHost(Dictionary<string, string> settings) : WebApplicationFactory<CatalogController>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        foreach (var (name, value) in settings)
            builder.UseSetting(name, value);
        builder.ConfigureTestServices(services => services
            .AddMassTransitTestHarness()
            .AddSingleton<IPolicyEvaluator, EveryoneIsAdmin>());
    }

    /// <summary>The sign-in rules have their own tests in Authentication.IntegrationTests.</summary>
    private sealed class EveryoneIsAdmin : IPolicyEvaluator
    {
        public Task<AuthenticateResult> AuthenticateAsync(AuthorizationPolicy policy, HttpContext context) =>
            Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity("test")), "test")));

        public Task<PolicyAuthorizationResult> AuthorizeAsync(AuthorizationPolicy policy,
            AuthenticateResult authenticationResult, HttpContext context, object? resource) =>
            Task.FromResult(PolicyAuthorizationResult.Success());
    }
}
