using System.Collections.Concurrent;
using System.Net;
using System.Text;
using EventBus.Messages.Common;
using MassTransit;
using MassTransit.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Asp.Versioning;
using Common.Api;
using Common.Logging;
using Ordering.API.Controllers;
using Ordering.API.Extensions;
using Ordering.Application.Extensions;
using Ordering.Core.Entities;
using Ordering.Infrastructure.Data;
using Ordering.Infrastructure.Extensions;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Json;
using Tests.Shared;

namespace Ordering.IntegrationTests;

/// <summary>
/// Old clients and messages that are already in a queue can still send card fields. They must be
/// accepted, and the card data must not be stored, returned or logged.
/// </summary>
[Collection(SqlServerCollection.Name)]
public class CardDataTests(SqlServerFixture sql) : IAsyncLifetime
{
    private const string CardName = "CARD-NAME-SENTINEL";
    private const string CardNumber = "4111111111111111";
    private const string Expiration = "EXPIRATION-SENTINEL";
    private const string Cvv = "CVV-SENTINEL";
    private static readonly string[] CardValues = [CardName, CardNumber, Expiration, Cvv];

    private readonly LogCollector _logs = new();
    private readonly string _connectionString = sql.NewDatabaseConnectionString();
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private ITestHarness _harness = null!;

    public async Task InitializeAsync()
    {
        await using (var context = SqlServerFixture.CreateContext(_connectionString))
            await context.Database.MigrateAsync();

        // Same controllers, application, infrastructure and endpoints as Program.cs, with the
        // in-memory transport instead of RabbitMQ. Same logger too, but all log levels are collected.
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["ConnectionStrings:OrderingConnectionString"] = _connectionString;
        builder.Configuration["ElasticConfiguration:Uri"] = "";
        builder.Logging.ClearProviders();
        builder.Host.UseSerilog((context, configuration) =>
        {
            Logging.ConfigureLogger(context, configuration);
            configuration.MinimumLevel.Verbose().WriteTo.Sink(_logs);
        });
        builder.Services.AddControllers().AddApplicationPart(typeof(OrderController).Assembly);
        builder.Services.AddApiProblemDetails();
        builder.Services.AddApiVersioning(options => options.DefaultApiVersion = new ApiVersion(1, 0));
        builder.Services.AddApplicationServices();
        builder.Services.AddInfraServices(builder.Configuration);
        builder.Services.AddMassTransitTestHarness(x =>
        {
            x.AddOrderingConsumers();
            x.UsingInMemory((ctx, cfg) => cfg.ConfigureOrderingEndpoints(ctx));
        });

        builder.AddSignedInCaller();

        _app = builder.Build();
        _app.UseApiExceptionHandler();
        _app.UseSignedInCaller("admin-id", ApiAuthentication.AdminRole);
        _app.MapControllers();
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.Single()) };
        _harness = _app.Services.GetRequiredService<ITestHarness>();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Queued_message_with_card_fields_creates_an_order_without_them()
    {
        var endpoint = await _harness.Bus.GetSendEndpoint(new Uri($"queue:{EventBusConstant.BasketCheckoutQueue}"));
        await endpoint.Send(new OldCheckoutEvent
        {
            CorrelationId = Guid.NewGuid().ToString(), UserName = "queued", TotalPrice = 750, FirstName = "Old",
            LastName = "Message", EmailAddress = "old@example.com", AddressLine = "1 Test Street", Country = "VN",
            State = "HCM", ZipCode = "700000", PaymentMethod = 2,
            CardName = CardName, CardNumber = CardNumber, Expiration = Expiration, Cvv = Cvv
        });

        var order = await WaitForOrderAsync("queued");
        order.TotalPrice.ShouldBe(750);
        order.EmailAddress.ShouldBe("old@example.com");
        order.ZipCode.ShouldBe("700000");
        order.PaymentMethod.ShouldBe(2);
        await ShouldNotKeepCardDataAsync();
    }

    [Fact]
    public async Task Requests_with_card_fields_are_accepted_and_the_fields_are_ignored()
    {
        (await SendAsync(HttpMethod.Post, Body("client", "first@example.com"))).ShouldBe(HttpStatusCode.OK);
        var order = await WaitForOrderAsync("client");

        (await SendAsync(HttpMethod.Put, Body("client", "second@example.com", order.Id))).ShouldBe(HttpStatusCode.NoContent);
        (await WaitForOrderAsync("client")).EmailAddress.ShouldBe("second@example.com");

        var response = await _client.GetStringAsync("/api/v1/Order/client");
        response.ShouldContain("second@example.com");
        response.ShouldContain("\"paymentMethod\":1");
        foreach (var field in new[] { "cardName", "cardNumber", "expiration", "cvv" })
            response.ShouldNotContain(field, Case.Insensitive);
        await ShouldNotKeepCardDataAsync();
    }

    [Fact]
    public async Task Failed_request_logs_the_order_id_and_no_personal_data()
    {
        // The handler fails for a missing order.
        (await SendAsync(HttpMethod.Put, PersonalBody(id: 4242))).ShouldBe(HttpStatusCode.NotFound);

        _logs.Text.ShouldContain("\"RequestName\":\"UpdateOrderCommand\",\"RequestIdentifier\":\"OrderId 4242\"");
        ShouldNotLogPersonalData();
        await ShouldNotKeepCardDataAsync();
    }

    [Fact]
    public async Task Failed_database_write_logs_no_personal_data()
    {
        // The price is valid, but too large for the column. The exception of EF Core holds the order.
        (await SendAsync(HttpMethod.Post, PersonalBody(price: "100000000000000000000", correlationId: "checkout-42")))
            .ShouldBe(HttpStatusCode.InternalServerError);

        _logs.Text.ShouldContain("DbUpdateException");
        _logs.Text.ShouldContain("\"RequestName\":\"CheckoutOrderCommand\",\"RequestIdentifier\":\"CorrelationId checkout-42\"");
        ShouldNotLogPersonalData();
    }

    private void ShouldNotLogPersonalData()
    {
        foreach (var value in new[] { "FIRST-SENTINEL", "LAST-SENTINEL", "person@example.com", "ADDRESS-SENTINEL", "ZIP-SENTINEL" })
            _logs.Text.ShouldNotContain(value);
    }

    private static string PersonalBody(int id = 0, string price = "10", string correlationId = "") => $$"""
        {
          "id": {{id}}, "userName": "client", "totalPrice": {{price}}, "firstName": "FIRST-SENTINEL",
          "lastName": "LAST-SENTINEL", "emailAddress": "person@example.com", "addressLine": "ADDRESS-SENTINEL",
          "zipCode": "ZIP-SENTINEL", "correlationId": "{{correlationId}}", "paymentMethod": 1, "cvv": "{{Cvv}}"
        }
        """;

    private async Task ShouldNotKeepCardDataAsync()
    {
        foreach (var value in CardValues)
            _logs.Text.ShouldNotContain(value);

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        foreach (var table in new[] { "Orders", "Activities" })
        {
            await using var command = new SqlCommand($"SELECT (SELECT * FROM [{table}] FOR JSON PATH)", connection);
            var rows = await command.ExecuteScalarAsync() as string ?? string.Empty;
            foreach (var value in CardValues)
                rows.ShouldNotContain(value);
        }
    }

    private async Task<Order> WaitForOrderAsync(string userName)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (true)
        {
            await using (var context = SqlServerFixture.CreateContext(_connectionString))
                if (await context.Orders.SingleOrDefaultAsync(o => o.UserName == userName, timeout.Token) is { } order)
                    return order;
            await Task.Delay(50, timeout.Token);
        }
    }

    private async Task<HttpStatusCode> SendAsync(HttpMethod method, string json)
    {
        using var request = new HttpRequestMessage(method, "/api/v1/Order");
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await _client.SendAsync(request);
        return response.StatusCode;
    }

    private static string Body(string userName, string email, int id = 0) => $$"""
        {
          "id": {{id}}, "userName": "{{userName}}", "totalPrice": 10, "firstName": "Old", "lastName": "Client",
          "emailAddress": "{{email}}", "paymentMethod": 1,
          "cardName": "{{CardName}}", "cardNumber": "{{CardNumber}}", "expiration": "{{Expiration}}", "cvv": "{{Cvv}}"
        }
        """;

    /// <summary>The event as older versions of Basket publish it: same message type, with card fields.</summary>
    [MessageUrn("EventBus.Messages.Common:BasketCheckoutEvent")]
    public class OldCheckoutEvent
    {
        public string? CorrelationId { get; set; }
        public string? UserName { get; set; }
        public decimal? TotalPrice { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string? EmailAddress { get; set; }
        public string? AddressLine { get; set; }
        public string? Country { get; set; }
        public string? State { get; set; }
        public string? ZipCode { get; set; }
        public string? CardName { get; set; }
        public string? CardNumber { get; set; }
        public string? Expiration { get; set; }
        public string? Cvv { get; set; }
        public int? PaymentMethod { get; set; }
    }

    /// <summary>Keeps each log event as JSON, with all properties and exceptions.</summary>
    private sealed class LogCollector : ILogEventSink
    {
        private readonly ConcurrentQueue<string> _events = new();
        private readonly JsonFormatter _formatter = new(renderMessage: true);

        public string Text => string.Join('\n', _events);

        public void Emit(LogEvent logEvent)
        {
            using var writer = new StringWriter();
            _formatter.Format(logEvent, writer);
            _events.Enqueue(writer.ToString());
        }
    }
}
