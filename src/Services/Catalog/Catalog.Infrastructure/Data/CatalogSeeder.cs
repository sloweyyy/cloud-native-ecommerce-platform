using System.Diagnostics;
using System.Text.Json;
using Catalog.Core.Entities;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using Polly;
using Polly.Retry;

namespace Catalog.Infrastructure.Data;

/// <summary>
/// One-time startup initialisation for the catalog database: creates indexes and seeds the
/// brand/type/product reference data when the collections are empty. Safe to run concurrently
/// from several replicas: seed documents carry fixed ids, so racing inserts collide on _id and
/// the duplicates are ignored.
/// </summary>
public class CatalogSeeder
{
    // Case-insensitive comparison, matching the ToLower() checks in ProductRepository.
    public static readonly Collation CaseInsensitive = new("en", strength: CollationStrength.Secondary);

    /// <summary>
    /// A failure after this time is final. It is shorter than the 180 seconds of the startup
    /// probe. A new database can need more than two minutes when its image must be pulled.
    /// </summary>
    private static readonly TimeSpan RetryBudget = TimeSpan.FromSeconds(150);

    private const int DuplicateKeyErrorCode = 11000;

    private readonly ICatalogContext _context;
    private readonly ILogger<CatalogSeeder> _logger;

    public CatalogSeeder(ICatalogContext context, ILogger<CatalogSeeder> logger)
    {
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// Creates the indexes and the seed data. Retries while MongoDB is not reachable. Any other
    /// failure, or one that persists after the retry budget, is logged and rethrown so the
    /// process exits.
    /// </summary>
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var elapsed = Stopwatch.StartNew();
        var pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                // The driver throws TimeoutException when it finds no server. A wrong password is not retried.
                ShouldHandle = new PredicateBuilder().Handle<Exception>(ex =>
                    elapsed.Elapsed < RetryBudget &&
                    ex is (TimeoutException or MongoConnectionException) and not MongoAuthenticationException),
                MaxRetryAttempts = int.MaxValue,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromSeconds(2),
                MaxDelay = TimeSpan.FromSeconds(10),
                UseJitter = true,
                OnRetry = args =>
                {
                    _logger.LogWarning(args.Outcome.Exception,
                        "Catalog database initialisation failed (attempt {Attempt}); retrying in {Delay}",
                        args.AttemptNumber + 1, args.RetryDelay);
                    return default;
                }
            })
            .Build();

        try
        {
            await pipeline.ExecuteAsync(async token => await InitialiseAsync(token), cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Catalog database initialisation failed; shutting down");
            throw;
        }
    }

    private async Task InitialiseAsync(CancellationToken cancellationToken)
    {
        await EnsureUniqueNameIndexAsync(_context.Brands, cancellationToken);
        await EnsureUniqueNameIndexAsync(_context.Types, cancellationToken);

        await SeedCollectionAsync(_context.Brands, "brands.json", cancellationToken);
        await SeedCollectionAsync(_context.Types, "types.json", cancellationToken);

        var useLocalStack = Environment.GetEnvironmentVariable("USE_LOCALSTACK")?.ToLower() == "true";
        await SeedCollectionAsync(_context.Products, useLocalStack ? "products-local.json" : "products.json",
            cancellationToken);
    }

    private async Task EnsureUniqueNameIndexAsync<T>(IMongoCollection<T> collection,
        CancellationToken cancellationToken) where T : BaseEntity
    {
        var model = new CreateIndexModel<T>(
            Builders<T>.IndexKeys.Ascending("Name"),
            new CreateIndexOptions { Name = "ux_name", Unique = true, Collation = CaseInsensitive });
        try
        {
            await collection.Indexes.CreateOneAsync(model, cancellationToken: cancellationToken);
        }
        catch (MongoCommandException ex) when (ex.Code == DuplicateKeyErrorCode)
        {
            // Legacy data with duplicate names: keep serving; the repository's exists-check still
            // applies, but an operator must de-duplicate before the index can be built.
            _logger.LogWarning(ex, "Collection {Collection} has duplicate names; unique index not created",
                collection.CollectionNamespace.CollectionName);
        }
    }

    private async Task SeedCollectionAsync<T>(IMongoCollection<T> collection, string seedFile,
        CancellationToken cancellationToken)
    {
        if (await collection.Find(FilterDefinition<T>.Empty).AnyAsync(cancellationToken))
            return;

        var path = Path.Combine(AppContext.BaseDirectory, "Data", "SeedData", seedFile);
        var items = JsonSerializer.Deserialize<List<T>>(await File.ReadAllTextAsync(path, cancellationToken));
        if (items is null || items.Count == 0)
            return;

        try
        {
            await collection.InsertManyAsync(items, new InsertManyOptions { IsOrdered = false },
                cancellationToken);
        }
        catch (MongoBulkWriteException ex) when (ex.WriteErrors.All(e => e.Category == ServerErrorCategory.DuplicateKey))
        {
            // Another replica seeded concurrently; the remaining documents were still inserted.
        }

        _logger.LogInformation("Seeded {Collection} from {SeedFile}",
            collection.CollectionNamespace.CollectionName, seedFile);
    }
}
