using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Ordering.API.Extensions;
using Ordering.Infrastructure.Extensions;
using Tests.Shared;

namespace Ordering.IntegrationTests;

public class HealthTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Ready_follows_SQL_Server_and_live_stays_200()
    {
        var connectionString = sql.NewDatabaseConnectionString();
        await using (var context = SqlServerFixture.CreateContext(connectionString))
            await context.Database.EnsureCreatedAsync();

        await using var app = await StartAsync(connectionString);
        (await app.WaitForReadyAsync(HttpStatusCode.OK)).ShouldBe(HttpStatusCode.OK);

        await sql.PauseAsync();
        try
        {
            (await app.WaitForReadyAsync(HttpStatusCode.ServiceUnavailable)).ShouldBe(HttpStatusCode.ServiceUnavailable);
            (await app.LiveAsync()).ShouldBe(HttpStatusCode.OK);
        }
        finally
        {
            await sql.UnpauseAsync();
        }

        (await app.WaitForReadyAsync(HttpStatusCode.OK)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ready_is_503_when_SQL_Server_refuses_connections()
    {
        await using var app = await StartAsync("Server=127.0.0.1,1;Database=OrderDb;Integrated Security=false;User Id=x;Password=x");

        (await app.ReadyAsync()).ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await app.LiveAsync()).ShouldBe(HttpStatusCode.OK);
    }

    private static Task<HealthTestApp> StartAsync(string connectionString)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:OrderingConnectionString"] = connectionString
        }).Build();
        return HealthTestApp.StartAsync(services => services
            .AddInfraServices(configuration)
            .AddOrderingHealthChecks());
    }
}
