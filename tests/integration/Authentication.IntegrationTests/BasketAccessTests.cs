extern alias BasketApplication;
using System.Net;
using System.Collections.Concurrent;
using Basket.API.Controllers;
using BasketApplication::Basket.Application.Pricing;
using Basket.Core.Entities;
using Basket.Core.Repositories;
using EventBus.Messages.Common;
using EventBus.Messages.Events;
using MassTransit.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using static Authentication.IntegrationTests.AccessTable;

namespace Authentication.IntegrationTests;

public class BasketAccessTests(TestProvider provider) : IClassFixture<TestProvider>, IAsyncLifetime
{
    private const string SavedId = "000000000000000000000001";
    private const string NewId = "000000000000000000000002";

    private readonly ServiceHost<BasketController> _basket = NewHost(provider);

    /// <summary>Every endpoint of Basket. A new endpoint needs a row here.</summary>
    private static readonly Dictionary<string, AccessRow> Table = new()
    {
        ["ANY /health/live"] = Public("/health/live"),
        ["ANY /health/ready"] = Public("/health/ready"),
        ["GET /api/v1/Basket/GetBasket/{userName}"] = OwnerOrAdmin($"/api/v1/Basket/GetBasket/{Owner}"),
        ["DELETE /api/v1/Basket/DeleteBasket/{userName}"] = OwnerOrAdmin($"/api/v1/Basket/DeleteBasket/{Owner}"),
        ["POST /api/v1/Basket/CreateBasket"] = OwnerOrAdmin("/api/v1/Basket/CreateBasket", BasketJson(Owner)),
        ["POST /api/v1/Basket/Checkout"] = OwnerOnly("/api/v1/Basket/Checkout", CheckoutJson(Owner), HttpStatusCode.Accepted),
        ["POST /api/v2/Basket/Checkout"] = OwnerOnly("/api/v2/Basket/Checkout", CheckoutJson(Owner), HttpStatusCode.Accepted)
    };

    public static TheoryData<string, Caller> Rows => AccessTable.Rows(Table.Keys);

    private static ServiceHost<BasketController> NewHost(TestProvider provider, string environment = "Development",
        Action<IServiceCollection>? configure = null) => new(provider, new()
        {
            ["GrpcSettings:DiscountUrl"] = "http://127.0.0.1:1",
            ["BypassDiscount:Enabled"] = "true"
        }, services =>
        {
            services.AddSingleton<IDistributedCache, MemoryDistributedCache>();
            services.AddSingleton<IBasketRepository, MemoryBasketRepository>();
            services.AddSingleton<IProductCatalog, TwoProducts>();
            configure?.Invoke(services);
        }, environment);

    public Task InitializeAsync() => SaveBasketAsync(Owner);

    public Task DisposeAsync() => _basket.DisposeAsync().AsTask();

    [Fact]
    public void Every_endpoint_has_a_row_in_the_table() =>
        _basket.Endpoints().ShouldBe(Table.Keys, ignoreOrder: true);

    [Fact]
    public async Task New_endpoint_without_a_rule_is_found_and_is_closed()
    {
        await using var basket = NewHost(provider, configure: services =>
            services.AddControllers().AddApplicationPart(typeof(ForgottenController).Assembly));

        basket.Endpoints().Except(Table.Keys).ShouldBe(["GET /forgotten"]);
        (await basket.StatusAsync("GET", "/forgotten", null)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task Access(string endpoint, Caller caller)
    {
        var row = Table[endpoint];
        var expected = row.Expected[(int)caller];

        (await _basket.StatusAsync(endpoint.Split(' ')[0].Replace("ANY", "GET"), row.Path, provider.Token(caller), row.Json))
            .ShouldBe(expected);

        // A refused request changes nothing.
        if ((int)expected < 400) return;
        (await ProductsAsync(Owner)).ShouldBe(["saved"]);
        (await _basket.Services.GetRequiredService<ITestHarness>().Published.Any<BasketCheckoutEvent>()).ShouldBeFalse();
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    public async Task Checkout_without_a_name_takes_the_owner_from_the_token(string version)
    {
        (await _basket.StatusAsync("POST", $"/api/{version}/Basket/Checkout", provider.Token(Owner), CheckoutJson(null)))
            .ShouldBe(HttpStatusCode.Accepted);

        var published = _basket.Services.GetRequiredService<ITestHarness>().Published;
        var owner = version == "v1"
            ? (await published.SelectAsync<BasketCheckoutEvent>().FirstOrDefault())?.Context.Message.UserName
            : (await published.SelectAsync<BasketCheckoutEventV2>().FirstOrDefault())?.Context.Message.UserName;
        owner.ShouldBe(Owner);
        (await ProductsAsync(Owner)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Other_versions_and_similar_names_give_no_access()
    {
        // These actions have no version 2.
        (await _basket.StatusAsync("GET", $"/api/v2/Basket/GetBasket/{Owner}", provider.Token(OtherCustomer)))
            .ShouldNotBe(HttpStatusCode.OK);
        foreach (var name in new[] { Owner.ToUpperInvariant(), Owner + "%20" })
            (await _basket.StatusAsync("GET", $"/api/v1/Basket/GetBasket/{name}", provider.Token(Owner)))
                .ShouldNotBe(HttpStatusCode.OK, name);
        (await _basket.StatusAsync("POST", "/api/v1/Basket/Checkout", provider.Token(Owner), CheckoutJson(Owner.ToUpperInvariant())))
            .ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("v1", "Basket checkout published")]
    [InlineData("v2", "Basket checkout published")]
    public async Task Checkout_does_not_log_the_owner_or_the_email(string version, string message)
    {
        // Another owner, so that the setup of the test is not in the way.
        const string owner = "logged-owner";
        await SaveBasketAsync(owner);
        var token = provider.Token(owner);
        if (version == "v1")
            (await _basket.StatusAsync("POST", "/api/v1/Basket/Checkout", token, CheckoutJson(owner, "bad-email-value")))
                .ShouldBe(HttpStatusCode.BadRequest);
        (await _basket.StatusAsync("POST", $"/api/{version}/Basket/Checkout", token, CheckoutJson(owner)))
            .ShouldBe(HttpStatusCode.Accepted);

        // Only the lines that the services write with their own log levels.
        var lines = _basket.Logs.Text.Split('\n')
            .Where(line => line.Contains(" Basket.") || line.Contains(" Common.")).ToList();
        lines.ShouldContain(line => line.Contains(message));
        if (version == "v1") lines.ShouldContain(line => line.Contains("EmailAddress is not a valid") || line.Contains("Email Address is not a valid"));
        foreach (var value in new[] { owner, "bad-email-value", "person@example.com" })
            lines.ShouldNotContain(line => line.Contains(value));
        _basket.Logs.Text.ShouldNotContain(token);
    }

    [Theory]
    [InlineData("Development", HttpStatusCode.OK, HttpStatusCode.OK)]
    // Outside Development, Swagger does not exist. Unknown paths need sign-in too.
    [InlineData("Production", HttpStatusCode.Unauthorized, HttpStatusCode.NotFound)]
    public async Task Swagger_is_only_there_in_Development(string environment, HttpStatusCode noToken, HttpStatusCode withToken)
    {
        await using var basket = NewHost(provider, environment);

        foreach (var path in new[] { "/swagger/index.html", "/swagger/v1/swagger.json", "/swagger/v2/swagger.json" })
        {
            (await basket.StatusAsync("GET", path, null)).ShouldBe(noToken, path);
            (await basket.StatusAsync("GET", path, provider.Token(Owner))).ShouldBe(withToken, path);
        }

        (await basket.StatusAsync("GET", $"/api/v1/Basket/GetBasket/{Owner}", null)).ShouldBe(HttpStatusCode.Unauthorized);
        (await basket.StatusAsync("GET", "/health/live", null)).ShouldBe(HttpStatusCode.OK);
    }

    private async Task SaveBasketAsync(string owner)
    {
        await using var scope = _basket.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IBasketRepository>().UpdateBasket(new ShoppingCart(owner)
        {
            Items = [new ShoppingCartItem { ProductId = SavedId, ProductName = "saved", Quantity = 1, Price = 10, OriginalPrice = 10 }]
        });
    }

    private async Task<IEnumerable<string>> ProductsAsync(string owner)
    {
        await using var scope = _basket.Services.CreateAsyncScope();
        var basket = await scope.ServiceProvider.GetRequiredService<IBasketRepository>().GetBasket(owner);
        return basket?.Items.Select(item => item.ProductName) ?? [];
    }

    private static string BasketJson(string owner) => $$"""
        {"userName": "{{owner}}", "items": [{"productId": "{{NewId}}", "productName": "new", "imageFile": "p.png", "quantity": 1, "price": 20}]}
        """;

    private static string CheckoutJson(string? owner, string email = "person@example.com") => $$"""
        {
          {{(owner is null ? "" : $"\"userName\": \"{owner}\",")}} "firstName": "A", "lastName": "B", "emailAddress": "{{email}}",
          "addressLine": "1 Test Street", "country": "VN", "state": "HCM", "zipCode": "700000", "paymentMethod": 1
        }
        """;
}

/// <summary>These tests are about access. The tests with a real Redis are in Basket.IntegrationTests.</summary>
public sealed class MemoryBasketRepository : IBasketRepository
{
    private readonly ConcurrentDictionary<string, ShoppingCart> _baskets = new();

    public Task<ShoppingCart?> GetBasket(string userName) => Task.FromResult(_baskets.GetValueOrDefault(userName));

    public Task<ShoppingCart> UpdateBasket(ShoppingCart shoppingCart)
    {
        shoppingCart.CheckoutId = Guid.NewGuid();
        return Task.FromResult(_baskets[shoppingCart.UserName] = shoppingCart);
    }

    public Task<bool> ReplaceBasket(ShoppingCart shoppingCart, Guid expectedCheckoutId)
    {
        _baskets[shoppingCart.UserName] = shoppingCart;
        return Task.FromResult(true);
    }

    public Task DeleteBasket(string userName) => Task.FromResult(_baskets.TryRemove(userName, out _));

    public Task<bool> DeleteBasket(string userName, Guid expectedCheckoutId) =>
        Task.FromResult(_baskets.TryRemove(userName, out _));
}

public sealed class TwoProducts : IProductCatalog
{
    public Task<IReadOnlyDictionary<string, CatalogProduct?>> GetProducts(IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, CatalogProduct?>>(ids.ToDictionary(id => id,
            id => (CatalogProduct?)(id[^1] == '1' ? new(id, "saved", null, 10) : new(id, "new", "p.png", 20))));
}

/// <summary>An endpoint that someone added without a rule.</summary>
[ApiController]
public class ForgottenController : ControllerBase
{
    [HttpGet("/forgotten")]
    public string Get() => "secret";
}
