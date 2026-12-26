using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Asp.Versioning;
using Basket.API.Controllers;
using Basket.API.Extensions;
using Basket.Application.GrpcService;
using Basket.Application.Handlers;
using Common.Api;
using Common.Mediator;
using Discount.Grpc.Protos;
using FluentValidation;
using MassTransit;
using MassTransit.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Tests.Shared;

namespace Basket.IntegrationTests;

/// <summary>A web server that answers like Catalog. A test can change prices, delay or break it.</summary>
public sealed class FakeCatalog : IAsyncDisposable
{
    public const string Phone = "602d2149e773f2a3990b47f5";
    public const string Cable = "602d2149e773f2a3990b47f6";

    private readonly WebApplication _app;

    public ConcurrentDictionary<string, decimal> Prices { get; } = new() { [Phone] = 1500m, [Cable] = 20m };
    public ConcurrentQueue<string> Paths { get; } = new();

    /// <summary>Answers instead of the normal answer.</summary>
    public Func<HttpContext, Task>? Instead { get; set; }

    public string Url => _app.Urls.Single();

    private FakeCatalog(WebApplication app) => _app = app;

    public static async Task<FakeCatalog> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var catalog = new FakeCatalog(builder.Build());
        catalog._app.Run(catalog.AnswerAsync);
        await catalog._app.StartAsync();
        return catalog;
    }

    private async Task AnswerAsync(HttpContext context)
    {
        Paths.Enqueue(context.Request.Path);
        if (Instead is { } instead)
        {
            await instead(context);
            if (context.Response.HasStarted || context.Response.StatusCode != 200) return;
        }

        var id = context.Request.Path.Value!.Split('/')[^1];
        if (!Prices.TryGetValue(id, out var price))
        {
            context.Response.StatusCode = 404;
            return;
        }

        await context.Response.WriteAsJsonAsync(new { id, name = $"Product {id[^1]}", imageFile = "real.png", price });
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}

public sealed class FakeDiscount : IDiscountService
{
    public int Amount { get; set; }
    public bool Down { get; set; }

    public async Task<CouponModel> GetDiscount(string productName, CancellationToken cancellationToken = default) =>
        await FindDiscount(productName, cancellationToken) ?? new CouponModel();

    public Task<CouponModel?> FindDiscount(string productName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Down ? null : new CouponModel { ProductName = productName, Amount = Amount });
}

/// <summary>The controllers of Basket with a real Redis and the message bus in memory.</summary>
public sealed class BasketTestApp : IAsyncDisposable
{
    private readonly WebApplication _app;

    public string UserName { get; }
    public HttpClient Client { get; }
    public IServiceProvider Services => _app.Services;
    public ITestHarness Bus => Services.GetRequiredService<ITestHarness>();

    private BasketTestApp(WebApplication app, string userName)
    {
        (_app, UserName) = (app, userName);
        Client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
    }

    /// <param name="discount">Null: the real client, with an address where nobody answers.</param>
    public static async Task<BasketTestApp> StartAsync(string redis, string userName, string catalogUrl,
        FakeDiscount? discount)
    {
        // Development: a 500 response then shows the exception.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["CatalogSettings:CatalogUrl"] = catalogUrl;
        builder.Configuration["CatalogSettings:TimeoutSeconds"] = "1";
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(BasketController).Assembly);
        builder.Services.AddApiProblemDetails();
        builder.Services.AddApiVersioning(options => options.DefaultApiVersion = new ApiVersion(1, 0))
            .AddApiExplorer(options => options.SubstituteApiVersionInUrl = true);
        builder.Services.AddMediator(typeof(CreateShoppingCartCommandHandler).Assembly);
        builder.Services.AddValidatorsFromAssembly(typeof(CreateShoppingCartCommandHandler).Assembly);
        builder.Services.AddBasketStorage(redis);
        builder.Services.AddBasketPricing(builder.Configuration);
        builder.Services.AddGrpcClient<DiscountProtoService.DiscountProtoServiceClient>(options =>
            options.Address = new Uri("http://127.0.0.1:1"));
        if (discount is not null) builder.Services.Replace(ServiceDescriptor.Singleton<IDiscountService>(discount));
        builder.Services.AddMassTransitTestHarness();
        builder.AddSignedInCaller();

        var app = builder.Build();
        app.UseApiExceptionHandler();
        app.UseSignedInCaller(userName, "customer");
        app.MapControllers();
        await app.StartAsync();
        return new BasketTestApp(app, userName);
    }

    public Task<HttpResponseMessage> PostAsync(string path, string json) =>
        Client.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"));

    /// <param name="items">The items as JSON, so that a test can send every field.</param>
    public Task<HttpResponseMessage> SaveAsync(string items) =>
        PostAsync("/api/v1/Basket/CreateBasket", $$"""{"userName": "{{UserName}}", "items": [{{items}}]}""");

    public Task<HttpResponseMessage> CheckoutAsync(string version = "v1") =>
        PostAsync($"/api/{version}/Basket/Checkout",
            """
            {
              "totalPrice": 0.01, "firstName": "A", "lastName": "B", "emailAddress": "a@example.com",
              "addressLine": "1 Test Street", "country": "VN", "state": "HCM", "zipCode": "700000", "paymentMethod": 1
            }
            """);

    public async Task<JsonElement> BasketAsync() =>
        JsonDocument.Parse(await Client.GetStringAsync($"/api/v1/Basket/GetBasket/{UserName}")).RootElement;

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }
}
