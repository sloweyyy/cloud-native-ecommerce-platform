using System.Net;
using System.Text;
using System.Text.Json;
using Asp.Versioning;
using Basket.API.Controllers;
using Basket.Application.GrpcService;
using Basket.Application.Handlers;
using Basket.Core.Entities;
using Basket.Core.Repositories;
using Basket.Infrastructure.Repositories;
using Common.Api;
using Common.Mediator;
using EventBus.Messages.Common;
using FluentValidation;
using MassTransit;
using MassTransit.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tests.Shared;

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
        await using var app = await StartAsync(userName);
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IBasketRepository>().UpdateBasket(new ShoppingCart(userName)
            {
                Items = [new ShoppingCartItem { ProductId = "1", ProductName = "Phone", Quantity = 2, Price = 50 }]
            });

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var body = $$"""
            {
              "userName": "{{userName}}", "totalPrice": 0, "firstName": "A", "lastName": "B",
              "emailAddress": "a@example.com", "addressLine": "1 Test Street", "country": "VN", "state": "HCM",
              "zipCode": "700000", "paymentMethod": 1{{cardFields}}
            }
            """;
        using var response = await client.PostAsync("/api/v1/Basket/Checkout",
            new StringContent(body, Encoding.UTF8, "application/json"));

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        var published = await app.Services.GetRequiredService<ITestHarness>()
            .Published.SelectAsync<BasketCheckoutEvent>().FirstOrDefault();
        published.ShouldNotBeNull();
        var message = JsonSerializer.Serialize(published.MessageObject);
        message.ShouldContain("\"PaymentMethod\":1");
        message.ShouldContain("\"TotalPrice\":100");
        foreach (var text in new[] { "card", "expiration", "cvv", "4111111111111111" })
            message.ShouldNotContain(text, Case.Insensitive);
    }

    private async Task<WebApplication> StartAsync(string userName)
    {
        // Development: a 500 response then shows the exception.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(BasketController).Assembly);
        builder.Services.AddApiProblemDetails();
        builder.Services.AddApiVersioning(options => options.DefaultApiVersion = new ApiVersion(1, 0))
            .AddApiExplorer(options => options.SubstituteApiVersionInUrl = true);
        builder.Services.AddMediator(typeof(CreateShoppingCartCommandHandler).Assembly);
        builder.Services.AddValidatorsFromAssembly(typeof(CreateShoppingCartCommandHandler).Assembly);
        builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redis.ConnectionString);
        builder.Services.AddScoped<IBasketRepository, BasketRepository>();
        builder.Services.AddScoped(_ => Substitute.For<IDiscountService>());
        builder.Services.AddMassTransitTestHarness();

        builder.AddSignedInCaller();

        var app = builder.Build();
        app.UseApiExceptionHandler();
        app.UseSignedInCaller(userName, "customer");
        app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
