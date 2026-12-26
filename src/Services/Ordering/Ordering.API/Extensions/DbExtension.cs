using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Polly;
using Polly.Retry;

namespace Ordering.API.Extensions;

public static class DbExtension
{
    /// <summary>
    /// A failure after this time is final. It is shorter than the 180 seconds of the startup
    /// probe. A new database can need more than two minutes when its image must be pulled.
    /// </summary>
    private static readonly TimeSpan RetryBudget = TimeSpan.FromSeconds(150);

    /// <summary>
    /// The migration does not fit the database, so a new attempt gives the same error: syntax,
    /// unknown or existing column or table, permission, NULL, constraint, or a failed ALTER or DROP.
    /// </summary>
    private static readonly int[] WrongMigrationErrors =
        [102, 156, 207, 208, 229, 262, 515, 547, 1750, 2627, 2705, 2714, 3701, 3728, 4902, 4922, 4924];

    /// <summary>
    /// Applies pending EF Core migrations and runs <paramref name="seeder"/>, retrying transient
    /// database failures (e.g. SQL Server still starting). Any non-transient failure, or a
    /// transient one that persists after the retry budget, is logged as critical and rethrown so the
    /// process exits instead of serving traffic against an unmigrated database.
    /// </summary>
    public static async Task<IHost> MigrateDatabaseAsync<TContext>(this IHost host,
        Func<TContext, IServiceProvider, CancellationToken, Task> seeder,
        CancellationToken cancellationToken = default)
        where TContext : DbContext
    {
        var logger = host.Services.GetRequiredService<ILogger<TContext>>();
        var contextName = typeof(TContext).Name;

        var elapsed = Stopwatch.StartNew();
        var pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(ex =>
                    elapsed.Elapsed < RetryBudget && IsTransient(ex)),
                MaxRetryAttempts = int.MaxValue,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromSeconds(2),
                MaxDelay = TimeSpan.FromSeconds(10),
                UseJitter = true,
                OnRetry = args =>
                {
                    logger.LogWarning(args.Outcome.Exception,
                        "Migration of {DbContext} failed (attempt {Attempt}); retrying in {Delay}",
                        contextName, args.AttemptNumber + 1, args.RetryDelay);
                    return default;
                }
            })
            .Build();

        try
        {
            logger.LogInformation("Started Db Migration: {DbContext}", contextName);
            await pipeline.ExecuteAsync(async token =>
            {
                // Fresh scope per attempt so a failed attempt never reuses a broken DbContext.
                await using var scope = host.Services.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var context = services.GetRequiredService<TContext>();
                await context.Database.MigrateAsync(token);
                await seeder(context, services, token);
            }, cancellationToken);
            logger.LogInformation("Migration Completed: {DbContext}", contextName);
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Database migration failed for {DbContext}; shutting down", contextName);
            throw;
        }

        return host;
    }

    /// <summary>
    /// Connection/timeout style failures, including the ones EF's retrying execution strategy
    /// wraps (<see cref="RetryLimitExceededException"/>, <see cref="DbUpdateException"/>).
    /// Deterministic errors such as pending model changes are not retried.
    /// </summary>
    /// <remarks>A login error is retried: SQL Server also gives it while it starts.</remarks>
    private static bool IsTransient(Exception exception)
    {
        for (var ex = exception; ex is not null; ex = ex.InnerException)
        {
            if (ex is SqlException sql && WrongMigrationErrors.Contains(sql.Number))
                return false;
            if (ex is SqlException or TimeoutException or RetryLimitExceededException)
                return true;
        }

        return false;
    }
}
