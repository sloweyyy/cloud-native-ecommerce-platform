using System.Net;
using Catalog.API.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using Tests.Shared;

namespace Catalog.IntegrationTests;

public class HealthTests(MongoFixture mongo) : IClassFixture<MongoFixture>
{
    [Fact]
    public async Task Ready_follows_MongoDB_and_live_stays_200()
    {
        await using var app = await StartAsync(mongo.ConnectionString);
        (await app.WaitForReadyAsync(HttpStatusCode.OK)).ShouldBe(HttpStatusCode.OK);

        await mongo.Container.PauseAsync();
        try
        {
            (await app.WaitForReadyAsync(HttpStatusCode.ServiceUnavailable)).ShouldBe(HttpStatusCode.ServiceUnavailable);
            (await app.LiveAsync()).ShouldBe(HttpStatusCode.OK);
        }
        finally
        {
            await mongo.Container.UnpauseAsync();
        }

        (await app.WaitForReadyAsync(HttpStatusCode.OK)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ready_is_503_when_MongoDB_refuses_connections()
    {
        await using var app = await StartAsync("mongodb://127.0.0.1:1");

        (await app.ReadyAsync()).ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await app.LiveAsync()).ShouldBe(HttpStatusCode.OK);
    }

    private static Task<HealthTestApp> StartAsync(string connectionString)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DatabaseSettings:DatabaseName"] = "CatalogDb"
        }).Build();
        return HealthTestApp.StartAsync(services => services
            .AddSingleton<IMongoClient>(new MongoClient(connectionString))
            .AddCatalogHealthChecks(configuration));
    }
}
