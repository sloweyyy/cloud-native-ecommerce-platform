using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using EventBus.Messages.Common;
using EventBus.Messages.Events;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ordering.API.Controllers;
using Ordering.Core.Entities;
using Ordering.Infrastructure.Data;
using Ordering.IntegrationTests;
using static Authentication.IntegrationTests.AccessTable;

namespace Authentication.IntegrationTests;

/// <summary>The real Ordering with SQL Server. The tests share one database.</summary>
public sealed class OrderingFixture : IAsyncLifetime
{
    private readonly SqlServerFixture _sql = new();
    private string _database = null!;

    public TestProvider Provider { get; } = new();
    public ServiceHost<OrderController> Host { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_sql.InitializeAsync(), Provider.InitializeAsync());
        _database = _sql.NewDatabaseConnectionString();
        Host = NewHost();
    }

    /// <summary>The service with the same database.</summary>
    public ServiceHost<OrderController> NewHost() =>
        new(Provider, new() { ["ConnectionStrings:OrderingConnectionString"] = _database });

    public async Task DisposeAsync()
    {
        await Host.DisposeAsync();
        await Provider.DisposeAsync();
        await _sql.DisposeAsync();
    }
}

public class OrderingAccessTests(OrderingFixture fixture) : IClassFixture<OrderingFixture>
{
    private const string Id = "{id}";
    private const int MissingId = 987654;
    private readonly ServiceHost<OrderController> _ordering = fixture.Host;

    /// <summary>Every endpoint of Ordering. A new endpoint needs a row here.</summary>
    private static readonly Dictionary<string, AccessRow> Table = new()
    {
        ["ANY /health/live"] = Public("/health/live"),
        ["ANY /health/ready"] = Public("/health/ready"),
        ["GET /api/v1/Order"] = AdminOnly("/api/v1/Order"),
        ["GET /api/v1/Order/{userName}"] = OwnerOrAdmin($"/api/v1/Order/{Owner}"),
        ["POST /api/v1/Order"] = AdminOnly("/api/v1/Order", OrderJson("0")),
        ["PUT /api/v1/Order"] = AdminOnly("/api/v1/Order", OrderJson(Id), HttpStatusCode.NoContent),
        ["DELETE /api/v1/Order/{id}"] = AdminOnly($"/api/v1/Order/{Id}", success: HttpStatusCode.NoContent),
        ["GET /api/v1/Activity"] = AdminOnly("/api/v1/Activity")
    };

    public static TheoryData<string, Caller> Rows => AccessTable.Rows(Table.Keys);

    [Fact]
    public void Every_endpoint_has_a_row_in_the_table() =>
        _ordering.Endpoints().ShouldBe(Table.Keys, ignoreOrder: true);

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task Access(string endpoint, Caller caller)
    {
        var id = (await AddOrderAsync(Owner)).ToString();
        var count = await CountAsync();
        var row = Table[endpoint];
        var expected = row.Expected[(int)caller];

        (await _ordering.StatusAsync(endpoint.Split(' ')[0].Replace("ANY", "GET"), row.Path.Replace(Id, id),
            fixture.Provider.Token(caller), row.Json?.Replace(Id, id))).ShouldBe(expected);

        // A refused request changes nothing.
        if ((int)expected < 400) return;
        (await CountAsync()).ShouldBe(count);
        (await FindAsync(int.Parse(id)))!.EmailAddress.ShouldBe("before@example.com");
    }

    [Fact]
    public async Task Other_version_numbers_have_the_same_rules()
    {
        foreach (var (endpoint, row) in Table.Where(row => row.Key.Contains("/api/v1/Order")))
            foreach (var version in new[] { "v2", "v1.0", "v99" })
                foreach (var caller in new[] { Caller.NoToken, Caller.BadToken, Caller.OtherCustomer })
                    (await _ordering.StatusAsync(endpoint.Split(' ')[0], row.Path.Replace("v1", version).Replace(Id, "1"),
                            fixture.Provider.Token(caller), row.Json?.Replace(Id, "1")))
                        .ShouldBe(row.Expected[(int)caller], $"{endpoint} {version} {caller}");
    }

    [Theory]
    [InlineData(Caller.Owner)]
    [InlineData(Caller.OtherCustomer)]
    public async Task Customer_cannot_see_whether_an_order_exists(Caller caller)
    {
        var token = fixture.Provider.Token(caller);
        var existing = await AddOrderAsync(Owner);

        foreach (var (method, path, json) in new[] { ("DELETE", "/api/v1/Order/{id}", null), ("PUT", "/api/v1/Order", OrderJson(Id)) })
        {
            using var found = await _ordering.SendAsync(method, path.Replace(Id, $"{existing}"), token, json?.Replace(Id, $"{existing}"));
            using var missing = await _ordering.SendAsync(method, path.Replace(Id, $"{MissingId}"), token, json?.Replace(Id, $"{MissingId}"));
            found.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            missing.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await missing.Content.ReadAsStringAsync()).ShouldBe(await found.Content.ReadAsStringAsync());
        }

        // The same for the orders of a user with orders and of a user without orders.
        var stranger = fixture.Provider.Token("stranger");
        (await _ordering.StatusAsync("GET", $"/api/v1/Order/{Owner}", stranger)).ShouldBe(HttpStatusCode.Forbidden);
        (await _ordering.StatusAsync("GET", "/api/v1/Order/nobody", stranger)).ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Owner_that_differs_only_in_case_gets_only_their_own_orders()
    {
        // SQL Server compares names without case.
        var lower = await AddOrderAsync("case-id");
        await AddOrderAsync("CASE-ID");

        var orders = await JsonAsync("/api/v1/Order/case-id", fixture.Provider.Token("case-id"));

        orders.AsArray().Select(order => (int)order!["id"]!).ShouldBe([lower]);
    }

    [Fact]
    public async Task Admin_reads_the_orders_of_all_customers_in_pages()
    {
        var first = await AddOrderAsync("page-a");
        var second = await AddOrderAsync("page-b");
        var admin = fixture.Provider.Token(Caller.Admin);

        var page = await JsonAsync("/api/v1/Order?pageIndex=0&pageSize=1", admin);
        page["items"]!.AsArray().Select(order => (int)order!["id"]!).ShouldBe([second]);
        ((int)page["totalCount"]!).ShouldBe(await CountAsync());
        ((int)page["totalPages"]!).ShouldBe(await CountAsync());
        page = await JsonAsync("/api/v1/Order?pageIndex=1&pageSize=1", admin);
        page["items"]!.AsArray().Select(order => (int)order!["id"]!).ShouldBe([first]);

        // Values out of range do not fail and do not return everything.
        ((int)(await JsonAsync("/api/v1/Order?pageIndex=-1&pageSize=0", admin))["pageSize"]!).ShouldBe(1);
        page = await JsonAsync($"/api/v1/Order?pageIndex={int.MaxValue}&pageSize={int.MaxValue}", admin);
        ((int)page["pageSize"]!).ShouldBe(100);
        page["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Sample_order_belongs_to_the_customer_of_the_local_realm()
    {
        var realm = JsonNode.Parse(await File.ReadAllTextAsync("realm/local.json"))!;
        var customer = (string)realm["users"]!.AsArray().Single(user => (string)user!["username"]! == "customer")!["id"]!;

        var orders = await JsonAsync($"/api/v1/Order/{customer}", fixture.Provider.Token(customer));

        orders.AsArray().Count.ShouldBe(1);
        (await FindAsync((int)orders[0]!["id"]!))!.CreatedBy.ShouldBe("ordering-service");
    }

    [Fact]
    public async Task Existing_orders_stay_and_only_an_admin_sees_them()
    {
        var old = await AddOrderAsync("old-name@example.com");
        await using var scope = _ordering.Services.CreateAsyncScope();
        await OrderContextSeed.SeedAsync(scope.ServiceProvider.GetRequiredService<OrderContext>(),
            scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<OrderContextSeed>>());

        (await FindAsync(old)).ShouldNotBeNull();
        (await _ordering.StatusAsync("GET", "/api/v1/Order/old-name@example.com", fixture.Provider.Token(Caller.Owner)))
            .ShouldBe(HttpStatusCode.Forbidden);
        (await JsonAsync("/api/v1/Order/old-name@example.com", fixture.Provider.Token(Caller.Admin))).AsArray().Count.ShouldBe(1);
    }

    [Fact]
    public async Task Order_keeps_the_admin_who_created_it_and_the_admin_who_changed_it()
    {
        // A name in the body changes nothing.
        var json = OrderJson("0").Replace("\"id\": 0,", "\"id\": 0, \"createdBy\": \"forged\", \"lastModifiedBy\": \"forged\",");
        using var created = await _ordering.SendAsync("POST", "/api/v1/Order", fixture.Provider.Token("first-admin", ["admin"]), json);
        created.StatusCode.ShouldBe(HttpStatusCode.OK);
        var id = await created.Content.ReadFromJsonAsync<int>();

        var order = (await FindAsync(id))!;
        order.CreatedBy.ShouldBe("first-admin");
        order.LastModifiedBy.ShouldBeNull();
        var activity = (await _ordering.Services.GetRequiredService<ITestHarness>().Published
            .SelectAsync<OrderActivityEvent>(message => message.Context.Message.OrderId == id).FirstOrDefault())!;
        activity.Context.Message.Actor.ShouldBe("first-admin");

        (await _ordering.StatusAsync("PUT", "/api/v1/Order", fixture.Provider.Token("second-admin", ["admin"]),
            json.Replace("\"id\": 0", $"\"id\": {id}"))).ShouldBe(HttpStatusCode.NoContent);
        order = (await FindAsync(id))!;
        order.CreatedBy.ShouldBe("first-admin");
        order.LastModifiedBy.ShouldBe("second-admin");
        // The owner is still the customer.
        order.UserName.ShouldBe(Owner);
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    public async Task Order_from_the_queue_has_the_name_of_the_service(string version)
    {
        var id = Guid.NewGuid().ToString();
        var bus = _ordering.Services.GetRequiredService<ITestHarness>().Bus;
        if (version == "v1")
            await bus.Publish(new BasketCheckoutEvent
            {
                CorrelationId = id, UserName = "queue-customer", TotalPrice = 5, FirstName = "A", LastName = "B",
                EmailAddress = "a@example.com", AddressLine = "1 Test Street", Country = "VN", State = "HCM",
                ZipCode = "700000", PaymentMethod = 1
            });
        else
            await bus.Publish(new BasketCheckoutEventV2 { CorrelationId = id, UserName = "queue-customer", TotalPrice = 5 });

        Order? order = null;
        for (var i = 0; i < 300 && order is null; i++)
        {
            await Task.Delay(100);
            order = await WithOrdersAsync(db => db.Orders.AsNoTracking().SingleOrDefaultAsync(row => row.CorrelationId == id));
        }

        order.ShouldNotBeNull();
        order.CreatedBy.ShouldBe("ordering-service");
        order.UserName.ShouldBe("queue-customer");
    }

    [Fact]
    public async Task Start_does_not_change_the_names_in_existing_orders()
    {
        var id = await AddOrderAsync("old-audit");
        await WithOrdersAsync(db => db.Database.ExecuteSqlAsync(
            $"UPDATE Orders SET CreatedBy = 'slowey', LastModifiedBy = 'slowey' WHERE Id = {id}"));

        await using (var again = fixture.NewHost())
            (await again.StatusAsync("GET", "/health/live", null)).ShouldBe(HttpStatusCode.OK);

        var order = (await FindAsync(id))!;
        order.CreatedBy.ShouldBe("slowey");
        order.LastModifiedBy.ShouldBe("slowey");
        // An admin who changes the order later does not change who created it.
        (await _ordering.StatusAsync("PUT", "/api/v1/Order", fixture.Provider.Token(Caller.Admin), OrderJson($"{id}")))
            .ShouldBe(HttpStatusCode.NoContent);
        order = (await FindAsync(id))!;
        order.CreatedBy.ShouldBe("slowey");
        order.LastModifiedBy.ShouldBe(Admin);
    }

    private async Task<JsonNode> JsonAsync(string path, string? token)
    {
        using var response = await _ordering.SendAsync("GET", path, token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    private async Task<T> WithOrdersAsync<T>(Func<OrderContext, Task<T>> action)
    {
        await using var scope = _ordering.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<OrderContext>());
    }

    private Task<int> AddOrderAsync(string owner) => WithOrdersAsync(async db =>
    {
        var order = new Order { UserName = owner, EmailAddress = "before@example.com", TotalPrice = 1 };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    });

    private Task<int> CountAsync() => WithOrdersAsync(db => db.Orders.CountAsync());

    private Task<Order?> FindAsync(int id) =>
        WithOrdersAsync(db => db.Orders.AsNoTracking().SingleOrDefaultAsync(order => order.Id == id));

    private static string OrderJson(string id) => $$"""
        {
          "id": {{id}}, "userName": "{{Owner}}", "totalPrice": 10, "firstName": "A", "lastName": "B",
          "emailAddress": "after@example.com", "paymentMethod": 1
        }
        """;
}
