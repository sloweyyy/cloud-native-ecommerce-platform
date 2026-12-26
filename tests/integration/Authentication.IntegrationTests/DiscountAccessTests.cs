using System.Net;
using Discount.API.Services;
using Discount.Core.Entities;
using Discount.Core.Repositories;
using Discount.Grpc.Protos;
using Discount.IntegrationTests;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Authentication.IntegrationTests;

/// <summary>The real Discount with PostgreSQL. The tests share one database.</summary>
public sealed class DiscountFixture : IAsyncLifetime
{
    public PostgresFixture Postgres { get; } = new();

    public TestProvider Provider { get; } = new();
    public ServiceHost<DiscountService> Host { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(Postgres.InitializeAsync(), Provider.InitializeAsync());
        Host = new ServiceHost<DiscountService>(Provider, new()
        {
            ["DatabaseSettings:ConnectionString"] = Postgres.NewDatabaseConnectionString()
        });
    }

    public async Task DisposeAsync()
    {
        await Host.DisposeAsync();
        await Provider.DisposeAsync();
        await Postgres.DisposeAsync();
    }
}

public class DiscountAccessTests(DiscountFixture fixture) : IClassFixture<DiscountFixture>
{
    private const string Service = "DiscountProtoService";

    // The expected answers are in the order of Caller.
    private static readonly StatusCode[] Open = [.. Enumerable.Repeat(StatusCode.OK, 5)];
    private static readonly StatusCode[] AdminOnly = [StatusCode.Unauthenticated, StatusCode.Unauthenticated,
        StatusCode.PermissionDenied, StatusCode.PermissionDenied, StatusCode.OK];
    // A method that does not exist. gRPC has an endpoint for these.
    private static readonly StatusCode[] Missing = [StatusCode.Unauthenticated, StatusCode.Unauthenticated,
        StatusCode.Unimplemented, StatusCode.Unimplemented, StatusCode.Unimplemented];

    /// <summary>
    /// Every endpoint of Discount except the text at "/" and the health endpoints. A new gRPC method needs a row here.
    /// The request gets the name and the id of a saved coupon.
    /// </summary>
    private static readonly Dictionary<string, (string Method, Func<string, int, IMessage> Request, StatusCode[] Expected)> Table = new()
    {
        [$"POST /{Service}/GetDiscount"] = ("GetDiscount", (name, _) => new GetDiscountRequest { ProductName = name }, Open),
        [$"POST /{Service}/CreateDiscount"] = ("CreateDiscount",
            (name, _) => new CreateDiscountRequest { Coupon = new CouponModel { ProductName = name + "-new", Description = "d", Amount = 999 } }, AdminOnly),
        [$"POST /{Service}/UpdateDiscount"] = ("UpdateDiscount",
            (name, id) => new UpdateDiscountRequest { Coupon = new CouponModel { Id = id, ProductName = name, Description = "d", Amount = 999 } }, AdminOnly),
        [$"POST /{Service}/DeleteDiscount"] = ("DeleteDiscount", (name, _) => new DeleteDiscountRequest { ProductName = name }, AdminOnly),
        [$"ANY /{Service}/{{unimplementedMethod}}"] = ("NoSuchMethod", (_, _) => new GetDiscountRequest(), Missing),
        ["ANY /{unimplementedService}/{unimplementedMethod}"] = ("/NoSuchService/NoSuchMethod", (_, _) => new GetDiscountRequest(), Missing)
    };

    public static TheoryData<string, Caller> Rows => AccessTable.Rows(Table.Keys);

    [Fact]
    public void Every_gRPC_method_has_a_row_in_the_table() =>
        fixture.Host.Endpoints().Select(WithoutConstraint).ShouldBe([.. Table.Keys, "GET /", "ANY /health/live", "ANY /health/ready"], ignoreOrder: true);

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task Access(string endpoint, Caller caller)
    {
        var name = $"coupon-{Guid.NewGuid():N}";
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var coupons = scope.ServiceProvider.GetRequiredService<IDiscountRepository>();
        await coupons.CreateDiscount(new Coupon { ProductName = name, Description = "d", Amount = 5 });
        var (method, request, expected) = Table[endpoint];

        (await CallAsync(method, request(name, (await coupons.GetDiscount(name)).Id), fixture.Provider.Token(caller)))
            .ShouldBe(expected[(int)caller]);

        // A refused call changes nothing.
        if (expected[(int)caller] == StatusCode.OK) return;
        (await coupons.GetDiscount(name)).Amount.ShouldBe(5);
        (await coupons.GetDiscount(name + "-new")).Amount.ShouldBe(0);
    }

    [Fact]
    public async Task Expired_token_does_not_stop_the_call_of_Basket() =>
        (await CallAsync("GetDiscount", new GetDiscountRequest { ProductName = "x" },
            fixture.Provider.Token(expiresIn: TimeSpan.FromHours(-1)))).ShouldBe(StatusCode.OK);

    [Fact]
    public async Task Text_at_the_root_is_public_and_other_paths_are_closed()
    {
        (await fixture.Host.StatusAsync("GET", "/", null)).ShouldBe(HttpStatusCode.OK);
        (await fixture.Host.StatusAsync("GET", "/api/v1/Discount", null)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_are_public(string path) =>
        (await fixture.Host.StatusAsync("GET", path, null)).ShouldBe(HttpStatusCode.OK);

    [Fact]
    public async Task Ready_fails_without_PostgreSQL_and_live_does_not()
    {
        // Its own database, because the other tests share theirs.
        var own = new DiscountFixture();
        await own.InitializeAsync();
        try
        {
            (await own.Host.StatusAsync("GET", "/health/ready", null)).ShouldBe(HttpStatusCode.OK);
            await own.Postgres.PauseAsync();
            (await own.Host.StatusAsync("GET", "/health/ready", null)).ShouldBe(HttpStatusCode.ServiceUnavailable);
            (await own.Host.StatusAsync("GET", "/health/live", null)).ShouldBe(HttpStatusCode.OK);
            await own.Postgres.UnpauseAsync();
        }
        finally
        {
            await own.DisposeAsync();
        }
    }

    /// <summary>"{unimplementedMethod:regex(...)}" becomes "{unimplementedMethod}".</summary>
    private static string WithoutConstraint(string endpoint) =>
        System.Text.RegularExpressions.Regex.Replace(endpoint, @"\{(\w+):[^/]*\}", "{$1}");

    private async Task<StatusCode> CallAsync(string method, IMessage request, string? token)
    {
        using var channel = GrpcChannel.ForAddress(fixture.Host.Server.BaseAddress,
            new GrpcChannelOptions { HttpHandler = fixture.Host.Server.CreateHandler() });
        var path = method.StartsWith('/') ? method.Split('/') : ["", Service, method];
        var call = new Method<IMessage, byte[]>(MethodType.Unary, path[1], path[2],
            Marshallers.Create<IMessage>(message => message.ToByteArray(), _ => throw new NotSupportedException()),
            Marshallers.Create<byte[]>(bytes => bytes, bytes => bytes));
        var headers = new Metadata();
        if (token is not null) headers.Add("authorization", $"Bearer {token}");
        try
        {
            await channel.CreateCallInvoker().AsyncUnaryCall(call, null, new CallOptions(headers), request);
            return StatusCode.OK;
        }
        catch (RpcException exception)
        {
            return exception.StatusCode;
        }
    }
}
