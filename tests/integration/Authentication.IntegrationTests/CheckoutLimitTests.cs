extern alias Gateway;
extern alias BasketApplication;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Basket.API.Controllers;
using Basket.Core.Entities;
using Basket.Core.Repositories;
using BasketApplication::Basket.Application.Pricing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Authentication.IntegrationTests;

/// <summary>The limit of checkouts for each customer, in the real Program of Basket.</summary>
public sealed class CheckoutLimitTests(TestProvider provider) : IClassFixture<TestProvider>, IAsyncLifetime
{
    private const string V1 = "/api/v1/Basket/Checkout";
    private const string V2 = "/api/v2/Basket/Checkout";
    private const HttpStatusCode Ok = HttpStatusCode.Accepted;
    private const HttpStatusCode Limited = HttpStatusCode.TooManyRequests;

    private readonly SteppedClock _clock = new();
    private ServiceHost<BasketController> _basket = null!;

    public Task InitializeAsync()
    {
        _basket = NewHost();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _basket.DisposeAsync().AsTask();

    [Fact]
    public async Task Three_checkouts_at_once_then_one_more_every_three_seconds()
    {
        (await CheckoutsAsync("alice", V1, 4)).ShouldBe([Ok, Ok, Ok, Limited]);

        _clock.Add(2.9);
        (await CheckoutsAsync("alice", V1, 1)).ShouldBe([Limited]);
        _clock.Add(0.1);
        (await CheckoutsAsync("alice", V1, 2)).ShouldBe([Ok, Limited]);

        // The pause gives back no more than the burst.
        _clock.Add(3600);
        (await CheckoutsAsync("alice", V1, 4)).ShouldBe([Ok, Ok, Ok, Limited]);
    }

    [Fact]
    public async Task Both_versions_share_one_count()
    {
        (await CheckoutsAsync("alice", V1, 2)).ShouldBe([Ok, Ok]);
        (await CheckoutsAsync("alice", V2, 2)).ShouldBe([Ok, Limited]);
        (await CheckoutsAsync("alice", V1, 1)).ShouldBe([Limited]);
    }

    [Fact]
    public async Task Customers_do_not_block_each_other_and_a_header_changes_nothing()
    {
        (await CheckoutsAsync("alice", V1, 4)).ShouldBe([Ok, Ok, Ok, Limited]);

        foreach (var header in new[] { "ClientId", "X-Forwarded-For", "X-Real-IP", "Forwarded", "Oc-Client", "sub" })
            (await CheckoutsAsync("alice", V1, 1, (header, "bob"))).ShouldBe([Limited], header);

        // The other customer has the full count, also with the headers of the first one.
        (await CheckoutsAsync("bob", V1, 4, ("ClientId", "alice"))).ShouldBe([Ok, Ok, Ok, Limited]);
    }

    [Fact]
    public async Task Requests_without_a_valid_token_do_not_use_the_count_of_the_customer()
    {
        var forged = provider.Token("alice", key: TestProvider.NewKey());
        for (var i = 0; i < 5; i++)
        {
            (await _basket.StatusAsync("POST", V1, null, Json)).ShouldBe(HttpStatusCode.Unauthorized);
            (await _basket.StatusAsync("POST", V1, forged, Json)).ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await CheckoutsAsync("alice", V1, 4)).ShouldBe([Ok, Ok, Ok, Limited]);
    }

    [Fact]
    public async Task Customer_can_confirm_at_once_after_a_price_change()
    {
        await SaveBasketAsync("alice", price: 5);
        var token = provider.Token("alice");

        (await _basket.StatusAsync("POST", V1, token, Json)).ShouldBe(HttpStatusCode.Conflict);
        (await _basket.StatusAsync("POST", V1, token, Json)).ShouldBe(Ok);
    }

    [Fact]
    public async Task Only_checkouts_are_limited_and_a_refused_one_changes_nothing()
    {
        await CheckoutsAsync("alice", V1, 3);
        await SaveBasketAsync("alice");
        var token = provider.Token("alice");

        (await _basket.StatusAsync("POST", V1, token, Json)).ShouldBe(Limited);

        for (var i = 0; i < 5; i++)
        {
            using var response = await _basket.SendAsync("GET", "/api/v1/Basket/GetBasket/alice", token);
            JsonNode.Parse(await response.Content.ReadAsStringAsync())!["items"]!.AsArray().Count.ShouldBe(1);
        }
    }

    [Fact]
    public async Task Parallel_checkouts_do_not_get_more_than_the_burst()
    {
        var token = provider.Token("alice");
        var answers = await Task.WhenAll(Enumerable.Range(0, 30)
            .Select(i => _basket.StatusAsync("POST", i % 2 == 0 ? V1 : V2, token, Json)));

        answers.Count(status => status != Limited).ShouldBe(3);
    }

    [Fact]
    public async Task Numbers_come_from_the_settings()
    {
        await using var basket = NewHost(("CheckoutLimit:Burst", "1"), ("CheckoutLimit:SecondsPerCheckout", "10"));
        var token = provider.Token("alice");

        (await basket.StatusAsync("POST", V1, token, Json)).ShouldNotBe(Limited);
        using var response = await basket.SendAsync("POST", V1, token, Json);

        response.StatusCode.ShouldBe(Limited);
        response.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("Burst", "0")]
    [InlineData("Burst", "-1")]
    [InlineData("Burst", "101")]
    [InlineData("SecondsPerCheckout", "0")]
    [InlineData("SecondsPerCheckout", "-3")]
    [InlineData("SecondsPerCheckout", "NaN")]
    [InlineData("SecondsPerCheckout", "3601")]
    public async Task Setting_that_makes_no_sense_stops_the_start(string name, string value)
    {
        await using var basket = NewHost(($"CheckoutLimit:{name}", value));

        Should.Throw<OptionsValidationException>(() => basket.CreateClient()).Message.ShouldContain($"CheckoutLimit:{name}");
    }

    [Theory]
    [InlineData("/Basket/Checkout")]
    [InlineData("/Basket/CheckoutV2")]
    public async Task Gateway_passes_the_answer_on_unchanged(string path)
    {
        // The gateway needs a real port.
        _basket.UseKestrel(0);
        _basket.StartServer();
        using var direct = _basket.CreateClient();
        await using var gateway = GatewayTo(direct.BaseAddress!);
        using var client = gateway.CreateClient();
        var token = provider.Token("alice");

        for (var i = 0; i < 3; i++)
        {
            await SaveBasketAsync("alice");
            using var allowed = await client.SendAsync(Request(path, token, ("ClientId", $"{i}")));
            allowed.StatusCode.ShouldBe(Ok);
        }

        _clock.Add(0.5);
        using var expected = await direct.SendAsync(Request(V1, token));
        using var actual = await client.SendAsync(Request(path, token, ("ClientId", "new")));

        actual.StatusCode.ShouldBe(Limited);
        // 2.5 seconds are left.
        actual.Headers.GetValues("Retry-After").ShouldBe(["3"]);
        actual.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var body = JsonNode.Parse(await actual.Content.ReadAsStringAsync())!.AsObject();
        ((int)body["status"]!).ShouldBe(429);
        ((string)body["code"]!).ShouldBe("too-many-requests");

        expected.StatusCode.ShouldBe(actual.StatusCode);
        expected.Headers.GetValues("Retry-After").ShouldBe(actual.Headers.GetValues("Retry-After"));
        expected.Content.Headers.ContentType.ShouldBe(actual.Content.Headers.ContentType);
        var expectedBody = JsonNode.Parse(await expected.Content.ReadAsStringAsync())!.AsObject();
        // These two differ for each request.
        foreach (var name in new[] { "traceId", "instance" })
        {
            body.Remove(name);
            expectedBody.Remove(name);
        }

        body.ToJsonString().ShouldBe(expectedBody.ToJsonString());

        // Another customer is not limited behind the same gateway.
        await SaveBasketAsync("bob");
        using var other = await client.SendAsync(Request(path, provider.Token("bob")));
        other.StatusCode.ShouldBe(Ok);
    }

    private static WebApplicationFactory<Gateway::Program> GatewayTo(Uri address) =>
        new WebApplicationFactory<Gateway::Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.ConfigureAppConfiguration((context, configuration) =>
                configuration.AddInMemoryCollection(context.Configuration.GetSection("Routes").GetChildren()
                    .SelectMany(route => new Dictionary<string, string?>
                    {
                        [$"{route.Path}:DownstreamHostAndPorts:0:Host"] = address.Host,
                        [$"{route.Path}:DownstreamHostAndPorts:0:Port"] = $"{address.Port}"
                    })));
        });

    private ServiceHost<BasketController> NewHost(params (string Name, string Value)[] settings)
    {
        var all = new Dictionary<string, string>
        {
            ["GrpcSettings:DiscountUrl"] = "http://127.0.0.1:1",
            ["BypassDiscount:Enabled"] = "true"
        };
        foreach (var (name, value) in settings) all[name] = value;
        return new ServiceHost<BasketController>(provider, all, services =>
        {
            services.AddSingleton<IDistributedCache, MemoryDistributedCache>();
            services.AddSingleton<IBasketRepository, MemoryBasketRepository>();
            services.AddSingleton<IProductCatalog, TwoProducts>();
            services.AddSingleton<TimeProvider>(_clock);
        });
    }

    /// <summary>Fills the basket and checks out, several times.</summary>
    private async Task<List<HttpStatusCode>> CheckoutsAsync(string customer, string path, int times,
        params (string Name, string Value)[] headers)
    {
        using var client = _basket.CreateClient();
        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < times; i++)
        {
            await SaveBasketAsync(customer);
            using var response = await client.SendAsync(Request(path, provider.Token(customer), headers));
            answers.Add(response.StatusCode);
        }

        return answers;
    }

    private async Task SaveBasketAsync(string owner, decimal price = 10)
    {
        await using var scope = _basket.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IBasketRepository>().UpdateBasket(new ShoppingCart(owner)
        {
            Items =
            [
                new ShoppingCartItem
                {
                    ProductId = "000000000000000000000001", ProductName = "saved", Quantity = 1, Price = price, OriginalPrice = price
                }
            ]
        });
    }

    private static HttpRequestMessage Request(string path, string token, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(Json, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        return request;
    }

    private const string Json = """
        {
          "firstName": "A", "lastName": "B", "emailAddress": "person@example.com",
          "addressLine": "1 Test Street", "country": "VN", "state": "HCM", "zipCode": "700000", "paymentMethod": 1
        }
        """;

    /// <summary>Stands still until a test moves it. The date stays real, because tokens expire.</summary>
    private sealed class SteppedClock : TimeProvider
    {
        private long _now = Stopwatch.GetTimestamp();

        public override long GetTimestamp() => Interlocked.Read(ref _now);

        public void Add(double seconds) => Interlocked.Add(ref _now, (long)Math.Round(seconds * TimestampFrequency));
    }
}
