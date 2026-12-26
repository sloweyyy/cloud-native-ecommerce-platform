using System.Text.Json;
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

    [Fact]
    public async Task Seeding_adds_every_product_of_the_file()
    {
        var context = CreateContext(mongo.ConnectionString);

        await new CatalogSeeder(context, NullLogger<CatalogSeeder>.Instance).SeedAsync();

        var file = Path.Combine(AppContext.BaseDirectory, "Data", "SeedData", "products.json");
        var expected = JsonSerializer.Deserialize<List<Product>>(await File.ReadAllTextAsync(file))!;
        var products = await context.Products.Find(FilterDefinition<Product>.Empty).ToListAsync();
        products.Select(p => p.Name).ShouldBe(expected.Select(p => p.Name), ignoreOrder: true);
    }

    [Fact]
    public async Task Seeding_does_not_change_a_catalog_that_has_products()
    {
        var context = CreateContext(mongo.ConnectionString);
        var seeder = new CatalogSeeder(context, NullLogger<CatalogSeeder>.Instance);
        await seeder.SeedAsync();
        // A database from before the monitor had its own id.
        await context.Products.DeleteOneAsync(p => p.Name == "GIGABYTE M28U Gaming Monitor");
        var before = await context.Products.CountDocumentsAsync(FilterDefinition<Product>.Empty);

        await seeder.SeedAsync();

        (await context.Products.CountDocumentsAsync(FilterDefinition<Product>.Empty)).ShouldBe(before);
        (await context.Products.Find(p => p.Id == "992d2149e773f2a3990b47fa").SingleAsync())
            .Name.ShouldBe("GIGABYTE AERO 16 Creator Laptop");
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
