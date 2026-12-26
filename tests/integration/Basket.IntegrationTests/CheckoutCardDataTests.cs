using System.Net;
using System.Text.Json;
using EventBus.Messages.Common;
using MassTransit.Testing;

namespace Basket.IntegrationTests;

/// <summary>Old clients can still send card fields. New clients do not send them.</summary>
public class CheckoutCardDataTests(RedisFixture redis) : IClassFixture<RedisFixture>
{
    private const string CardFields =
        """, "cardName": "CARD-NAME", "cardNumber": "4111111111111111", "expiration": "12/30", "cvv": "CVV-VALUE" """;

    [Theory]
    [InlineData("old-client", CardFields)]
    [InlineData("new-client", "")]
    public async Task Checkout_is_accepted_and_publishes_no_card_data(string userName, string cardFields)
    {
        await using var catalog = await FakeCatalog.StartAsync();
        catalog.Prices[FakeCatalog.Phone] = 50;
        await using var app = await BasketTestApp.StartAsync(redis.ConnectionString, userName, catalog.Url, new FakeDiscount());
        (await app.SaveAsync($$"""{"productId": "{{FakeCatalog.Phone}}", "quantity": 2}""")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = $$"""
            {
              "userName": "{{userName}}", "totalPrice": 0, "firstName": "A", "lastName": "B",
              "emailAddress": "a@example.com", "addressLine": "1 Test Street", "country": "VN", "state": "HCM",
              "zipCode": "700000", "paymentMethod": 1{{cardFields}}
            }
            """;
        using var response = await app.PostAsync("/api/v1/Basket/Checkout", body);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        var published = await app.Bus.Published.SelectAsync<BasketCheckoutEvent>().FirstOrDefault();
        published.ShouldNotBeNull();
        var message = JsonSerializer.Serialize(published.MessageObject);
        message.ShouldContain("\"PaymentMethod\":1");
        message.ShouldContain("\"TotalPrice\":100");
        foreach (var text in new[] { "card", "expiration", "cvv", "4111111111111111" })
            message.ShouldNotContain(text, Case.Insensitive);
    }
}
