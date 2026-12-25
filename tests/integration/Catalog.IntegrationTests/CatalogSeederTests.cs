using Catalog.Core.Entities;
using Catalog.Infrastructure.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;

namespace Catalog.IntegrationTests;

public class CatalogSeederTests(MongoFixture mongo) : IClassFixture<MongoFixture>
{
    [Fact]
    public async Task Seeding_waits_for_a_database_that_starts_later()
    {
        var context = CreateContext($"{mongo.ConnectionString}/?serverSelectionTimeoutMS=1000");

        await mongo.Container.PauseAsync();
        var seeding = new CatalogSeeder(context, NullLogger<CatalogSeeder>.Instance).SeedAsync();
        await Task.Delay(TimeSpan.FromSeconds(4));
        seeding.IsCompleted.ShouldBeFalse();
        await mongo.Container.UnpauseAsync();
        await seeding;

        (await context.Brands.CountDocumentsAsync(FilterDefinition<ProductBrand>.Empty)).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Seeding_fails_fast_when_the_password_is_wrong()
    {
        var context = CreateContext(mongo.ConnectionString.Replace("mongodb://", "mongodb://nobody:wrong@"));

        await Should.ThrowAsync<MongoAuthenticationException>(() =>
            new CatalogSeeder(context, NullLogger<CatalogSeeder>.Instance).SeedAsync()
                .WaitAsync(TimeSpan.FromSeconds(20)));
    }

    private static CatalogContext CreateContext(string connectionString)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DatabaseSettings:DatabaseName"] = $"Catalog_{Guid.NewGuid():N}",
            ["DatabaseSettings:BrandsCollection"] = "Brands",
            ["DatabaseSettings:TypesCollection"] = "Types",
            ["DatabaseSettings:CollectionName"] = "Products"
        }).Build();
        return new CatalogContext(new MongoClient(connectionString), configuration);
    }
}
