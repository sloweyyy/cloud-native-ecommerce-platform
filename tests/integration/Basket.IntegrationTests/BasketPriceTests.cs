using System.Net;
using System.Text.Json;
using Basket.Core.Repositories;
using EventBus.Messages.Common;
using EventBus.Messages.Events;
using MassTransit.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Basket.IntegrationTests.FakeCatalog;

namespace Basket.IntegrationTests;

/// <summary>Name and price of a basket item come only from Catalog, and the discount only from Discount.</summary>
public class BasketPriceTests(RedisFixture redis) : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private readonly FakeDiscount _discount = new() { Amount = 500 };
    private FakeCatalog _catalog = null!;
    private BasketTestApp _basket = null!;

    public async Task InitializeAsync()
    {
        _catalog = await FakeCatalog.StartAsync();
        _basket = await StartAsync(_catalog.Url, _discount);
    }

    public async Task DisposeAsync()
    {
        await _basket.DisposeAsync();
        await _catalog.DisposeAsync();
    }

    private Task<BasketTestApp> StartAsync(string catalogUrl, FakeDiscount? discount) =>
        BasketTestApp.StartAsync(redis.ConnectionString, Guid.NewGuid().ToString(), catalogUrl, discount);

    private static string Line(string id, int quantity = 1) => $$"""{"productId": "{{id}}", "quantity": {{quantity}}}""";

    private async Task SaveAsync(string items) => (await _basket.SaveAsync(items)).StatusCode.ShouldBe(HttpStatusCode.OK);

    private static async Task<JsonElement> ShouldFail(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(status, body);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = JsonDocument.Parse(body).RootElement;
        problem.GetProperty("code").GetString().ShouldBe(code);
        return problem;
    }

    /// <summary>All orders that Basket sent, as checkout id and total.</summary>
    private static List<(string Id, decimal? Total)> Orders(BasketTestApp basket) =>
    [
        .. basket.Bus.Published.Select<BasketCheckoutEvent>().Select(m => (m.Context.Message.CorrelationId, m.Context.Message.TotalPrice)),
        .. basket.Bus.Published.Select<BasketCheckoutEventV2>().Select(m => (m.Context.Message.CorrelationId, m.Context.Message.TotalPrice))
    ];

    private async Task StoreOldBasket(string items)
    {
        await using var scope = _basket.Services.CreateAsyncScope();
        // As an older version wrote it: without a checkout id.
        await scope.ServiceProvider.GetRequiredService<IDistributedCache>().SetStringAsync(_basket.UserName,
            $$"""{"UserName": "{{_basket.UserName}}", "Items": [{{items}}]}""");
    }

    [Fact]
    public async Task False_values_in_the_request_are_ignored()
    {
        await SaveAsync($$"""
            {"productId": "{{Phone}}", "quantity": 2, "price": 0.01, "originalPrice": 0.02, "discountAmount": 1499,
             "productName": "False name", "imageFile": "false.png"}
            """);

        var basket = await _basket.BasketAsync();
        var item = basket.GetProperty("items")[0];
        item.GetProperty("productName").GetString().ShouldBe("Product 5");
        item.GetProperty("imageFile").GetString().ShouldBe("real.png");
        item.GetProperty("originalPrice").GetDecimal().ShouldBe(1500);
        item.GetProperty("discountAmount").GetDecimal().ShouldBe(500);
        item.GetProperty("price").GetDecimal().ShouldBe(1000);
        basket.GetProperty("totalPrice").GetDecimal().ShouldBe(2000);
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    public async Task Checkout_orders_the_checked_total_and_empties_the_basket(string version)
    {
        await SaveAsync($"{Line(Phone, 2)}, {Line(Cable)}");
        // The cable costs 20 and the coupon is 500: the item is free, not negative.
        (await _basket.CheckoutAsync(version)).StatusCode.ShouldBe(HttpStatusCode.Accepted);

        Orders(_basket).ShouldHaveSingleItem().Total.ShouldBe(2000);
        (await _basket.BasketAsync()).GetProperty("items").GetArrayLength().ShouldBe(0);
    }

    [Theory]
    [InlineData("v1", 1600, 500)] // price up
    [InlineData("v2", 1400, 500)] // price down
    [InlineData("v1", 1500, 400)] // discount down
    [InlineData("v2", 1500, 600)] // discount up
    public async Task Changed_price_stops_the_checkout_and_is_shown(string version, int price, int discount)
    {
        await SaveAsync(Line(Phone, 2));
        _catalog.Prices[Phone] = price;
        _discount.Amount = discount;

        var problem = await ShouldFail(await _basket.CheckoutAsync(version), HttpStatusCode.Conflict, "basket-price-changed");

        problem.GetProperty("productIds").EnumerateArray().Select(id => id.GetString()).ShouldBe([Phone]);
        Orders(_basket).ShouldBeEmpty();
        (await _basket.BasketAsync()).GetProperty("totalPrice").GetDecimal().ShouldBe(2 * (price - discount));

        // The customer saw the new price and confirms again.
        (await _basket.CheckoutAsync(version)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        Orders(_basket).ShouldHaveSingleItem().Total.ShouldBe(2 * (price - discount));
    }

    [Fact]
    public async Task False_price_in_an_old_basket_is_not_ordered()
    {
        await StoreOldBasket($$"""{"ProductId": "{{Phone}}", "ProductName": "Product 5", "Quantity": 1, "Price": 0.01, "OriginalPrice": 0.01}""");

        await ShouldFail(await _basket.CheckoutAsync(), HttpStatusCode.Conflict, "basket-price-changed");

        Orders(_basket).ShouldBeEmpty();
        (await _basket.BasketAsync()).GetProperty("totalPrice").GetDecimal().ShouldBe(1000);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(101)]
    public async Task False_quantity_in_an_old_basket_is_not_ordered(int quantity)
    {
        await StoreOldBasket($$"""{"ProductId": "{{Phone}}", "Quantity": {{quantity}}, "Price": 1000, "OriginalPrice": 1500, "DiscountAmount": 500}""");

        await ShouldFail(await _basket.CheckoutAsync(), HttpStatusCode.BadRequest, "quantity-not-allowed");
        Orders(_basket).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)] // deleted
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Product_that_is_gone_or_has_no_price_stops_the_checkout(int? price)
    {
        await SaveAsync($"{Line(Phone)}, {Line(Cable)}");
        if (price is null) _catalog.Prices.TryRemove(Phone, out _);
        else _catalog.Prices[Phone] = price.Value;

        var problem = await ShouldFail(await _basket.CheckoutAsync(), HttpStatusCode.Conflict, "product-unavailable");

        problem.GetProperty("productIds").EnumerateArray().Select(id => id.GetString()).ShouldBe([Phone]);
        problem.GetProperty("detail").GetString()!.ShouldContain("Product 5");
        Orders(_basket).ShouldBeEmpty();
        (await _basket.BasketAsync()).GetProperty("items").GetArrayLength().ShouldBe(2);
        await ShouldFail(await _basket.SaveAsync(Line(Phone)), HttpStatusCode.BadRequest, "product-unavailable");
    }

    [Fact]
    public async Task Discount_down_saves_without_a_discount_but_stops_the_checkout()
    {
        await SaveAsync(Line(Phone));
        _discount.Down = true;

        await ShouldFail(await _basket.CheckoutAsync(), HttpStatusCode.ServiceUnavailable, "prices-not-available");
        Orders(_basket).ShouldBeEmpty();
        (await _basket.BasketAsync()).GetProperty("totalPrice").GetDecimal().ShouldBe(1000);

        await SaveAsync(Line(Phone));
        (await _basket.BasketAsync()).GetProperty("totalPrice").GetDecimal().ShouldBe(1500);
    }

    [Fact]
    public async Task Real_Discount_client_without_an_answer_stops_the_checkout()
    {
        await using var basket = await StartAsync(_catalog.Url, discount: null);

        (await basket.SaveAsync(Line(Phone))).StatusCode.ShouldBe(HttpStatusCode.OK);
        await ShouldFail(await basket.CheckoutAsync(), HttpStatusCode.ServiceUnavailable, "prices-not-available");
        Orders(basket).ShouldBeEmpty();
    }

    public static TheoryData<string, Func<HttpContext, Task>> BadAnswers => new()
    {
        { "slow", context => Task.Delay(TimeSpan.FromSeconds(20), context.RequestAborted) },
        { "error", context => Status(context, 500) },
        { "needs sign-in", context => Status(context, 401) },
        { "not JSON", context => context.Response.WriteAsync("<html>") },
        { "no price", context => context.Response.WriteAsync($$"""{"id": "{{Phone}}", "name": "Phone"}""") },
        { "another product", context => context.Response.WriteAsync($$"""{"id": "{{Cable}}", "name": "Cable", "price": 1}""") },
        { "too large", context => context.Response.WriteAsync(
            $$"""{"id": "{{Phone}}", "name": "Phone", "price": 1, "description": "{{new string('x', 300_000)}}"}""") },
        { "redirect", context =>
            {
                // Following it would give a good answer with a false price.
                if (context.Request.Query.ContainsKey("moved"))
                    return context.Response.WriteAsync($$"""{"id": "{{Phone}}", "name": "Phone", "price": 1}""");
                context.Response.Redirect(context.Request.Path + "?moved=1");
                return Task.CompletedTask;
            }
        }
    };

    private static Task Status(HttpContext context, int status)
    {
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }

    [Theory]
    [MemberData(nameof(BadAnswers), DisableDiscoveryEnumeration = true)]
    public async Task Without_a_good_answer_from_Catalog_nothing_is_saved_or_ordered(string name, Func<HttpContext, Task> answer)
    {
        await SaveAsync(Line(Phone));
        _catalog.Instead = answer;

        var both = await Task.WhenAll(_basket.SaveAsync(Line(Phone, 7)), _basket.CheckoutAsync());

        foreach (var response in both)
            (await ShouldFail(response, HttpStatusCode.ServiceUnavailable, "prices-not-available")).ShouldNotBe(default, name);
        Orders(_basket).ShouldBeEmpty();
        (await _basket.BasketAsync()).GetProperty("items")[0].GetProperty("quantity").GetInt32().ShouldBe(1);
    }

    [Theory]
    [InlineData("../../../admin")]
    [InlineData("..%2f..%2fadmin")]
    [InlineData("http://other.example.com/x")]
    [InlineData("602d2149e773f2a3990b47f5?x=1")]
    [InlineData("602d2149e773f2a3990b47f5\\n")]
    [InlineData("")]
    public async Task Product_id_with_another_format_never_reaches_Catalog(string id)
    {
        await ShouldFail(await _basket.SaveAsync(Line(id)), HttpStatusCode.BadRequest, "product-unavailable");
        _catalog.Paths.ShouldBeEmpty();
    }

    [Fact]
    public async Task Lines_of_one_product_become_one_line_and_the_limit_counts_after_that()
    {
        await SaveAsync($"{Line(Phone, 40)}, {Line(Cable)}, {Line(Phone.ToUpperInvariant(), 60)}");
        var items = (await _basket.BasketAsync()).GetProperty("items");
        items.GetArrayLength().ShouldBe(2);
        items[0].GetProperty("quantity").GetInt32().ShouldBe(100);
        _catalog.Paths.ShouldBe([$"/api/v1/Catalog/GetProductById/{Phone}", $"/api/v1/Catalog/GetProductById/{Cable}"], ignoreOrder: true);

        foreach (var lines in new[]
                 {
                     $"{Line(Phone, 41)}, {Line(Phone, 60)}", Line(Phone, 0), Line(Phone, -1), $"{Line(Phone, 5)}, {Line(Phone, -4)}",
                     // As int, these two add up to a negative number.
                     $"{Line(Phone, 1)}, {Line(Phone, int.MaxValue)}"
                 })
            await ShouldFail(await _basket.SaveAsync(lines), HttpStatusCode.BadRequest, "quantity-not-allowed");
    }

    [Fact]
    public async Task Basket_has_at_most_50_products()
    {
        var ids = Enumerable.Range(0, 51).Select(i => i.ToString("x24")).ToList();
        foreach (var id in ids) _catalog.Prices[id] = 10;

        await SaveAsync(string.Join(",", ids.Take(50).Select(id => Line(id))));
        await ShouldFail(await _basket.SaveAsync(string.Join(",", ids.Select(id => Line(id)))),
            HttpStatusCode.BadRequest, "too-many-products");
    }

    /// <summary>Holds every call to Catalog until the given number of calls has come.</summary>
    private TaskCompletionSource HoldCatalog(int calls, out Task allCame)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var came = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        _catalog.Instead = async _ =>
        {
            if (Interlocked.Increment(ref count) == calls) came.SetResult();
            await release.Task;
        };
        allCame = came.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return release;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // Saved by an older version, so the checkout has to set the id.
    public async Task Two_checkouts_at_once_send_the_same_id(bool oldBasket)
    {
        if (oldBasket)
            await StoreOldBasket($$"""{"ProductId": "{{Phone}}", "Quantity": 1, "Price": 1000, "OriginalPrice": 1500, "DiscountAmount": 500}""");
        else
            await SaveAsync(Line(Phone));
        var release = HoldCatalog(2, out var bothRead);

        var checkouts = new[] { _basket.CheckoutAsync("v1"), _basket.CheckoutAsync("v2") };
        await bothRead;
        release.SetResult();

        foreach (var response in await Task.WhenAll(checkouts)) response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        // Ordering makes one order for each id (see the tests of its consumers).
        var orders = Orders(_basket);
        orders.Count.ShouldBe(2);
        orders.Distinct().ShouldHaveSingleItem().Id.ShouldNotBe(Guid.Empty.ToString());
    }

    [Fact]
    public async Task Basket_with_new_prices_keeps_its_id()
    {
        await SaveAsync(Line(Phone));
        var before = await CheckoutIdAsync();
        _catalog.Prices[Phone] = 1600;
        await ShouldFail(await _basket.CheckoutAsync(), HttpStatusCode.Conflict, "basket-price-changed");
        (await CheckoutIdAsync()).ShouldBe(before);

        // A basket that the customer saves is a new one.
        await SaveAsync(Line(Phone));
        (await CheckoutIdAsync()).ShouldNotBe(before);
    }

    [Theory]
    [InlineData(1500, HttpStatusCode.Accepted)]
    [InlineData(1600, HttpStatusCode.Conflict)]
    public async Task Basket_that_was_saved_during_a_checkout_stays(int price, HttpStatusCode expected)
    {
        await SaveAsync(Line(Phone));
        var release = HoldCatalog(1, out var read);
        var checkout = _basket.CheckoutAsync();
        await read;

        // The save has its own calls, and they must not wait.
        _catalog.Instead = null;
        await SaveAsync($"{Line(Phone, 3)}, {Line(Cable)}");
        _catalog.Prices[Phone] = price;
        release.SetResult();

        (await checkout).StatusCode.ShouldBe(expected);
        var items = (await _basket.BasketAsync()).GetProperty("items");
        items.GetArrayLength().ShouldBe(2);
        items[0].GetProperty("quantity").GetInt32().ShouldBe(3);
    }

    private async Task<Guid> CheckoutIdAsync()
    {
        await using var scope = _basket.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IBasketRepository>().GetBasket(_basket.UserName))!.CheckoutId;
    }

    [Theory]
    [InlineData("")]
    [InlineData("catalog.api")]
    [InlineData("ftp://catalog.api")]
    public async Task Basket_does_not_start_without_a_usable_address_of_Catalog(string url) =>
        (await Should.ThrowAsync<OptionsValidationException>(() => StartAsync(url, _discount)))
        .Message.ShouldContain("CatalogUrl");
}
