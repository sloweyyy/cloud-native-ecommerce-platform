using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Ordering.API.Extensions;
using Ordering.Core.Entities;
using Ordering.Infrastructure.Data;
using Ordering.Infrastructure.Extensions;

namespace Ordering.IntegrationTests;

public class MigrationTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    private const string InitialCreate = "20240725154011_InitialCreate";
    private const string AddOrderCorrelationId = "20260927181650_AddOrderCorrelationId";
    private static readonly string[] CardColumns = ["CardName", "CardNumber", "Expiration", "Cvv"];

    [Fact]
    public void Model_has_no_pending_changes()
    {
        using var context = SqlServerFixture.CreateContext(sql.NewDatabaseConnectionString());

        context.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public async Task Migrations_create_the_full_schema_on_a_fresh_database()
    {
        await using var context = SqlServerFixture.CreateContext(sql.NewDatabaseConnectionString());

        await context.Database.MigrateAsync();

        (await context.Database.GetPendingMigrationsAsync()).ShouldBeEmpty();
        (await context.Database.GetAppliedMigrationsAsync())
            .ShouldBe(context.Database.GetMigrations(), ignoreOrder: false);
        var tables = await TablesAsync(context);
        tables.ShouldContain("Orders");
        tables.ShouldContain("Activities");

        // The schema is usable end to end.
        context.Activities.Add(new Activity
        {
            EventId = Guid.NewGuid(), ActivityType = "Order.Created", EntityType = "Order", EntityId = "1",
            Title = "Order Created", SourceService = "Ordering", OccurredAt = DateTime.UtcNow
        });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task Migrations_succeed_on_a_legacy_database_whose_Activities_table_came_from_the_seeder()
    {
        var connectionString = sql.NewDatabaseConnectionString();
        await using (var legacy = SqlServerFixture.CreateContext(connectionString))
        {
            // State of existing deployments: InitialCreate applied, Activities created by the
            // old OrderContextSeed raw-SQL fallback with no migration history row.
            await legacy.GetService<IMigrator>().MigrateAsync(InitialCreate);
            await legacy.Database.ExecuteSqlRawAsync(LegacyActivitiesDdl);
            await legacy.Database.ExecuteSqlRawAsync(
                "INSERT INTO [dbo].[Activities] ([EventId],[ActivityType],[EntityType],[EntityId],[Title],[SourceService],[OccurredAt]) " +
                "VALUES (NEWID(), 'Order.Created', 'Order', '1', 'Order Created', 'Ordering', SYSUTCDATETIME())");
        }

        await using var context = SqlServerFixture.CreateContext(connectionString);
        await context.Database.MigrateAsync();

        (await context.Database.GetPendingMigrationsAsync()).ShouldBeEmpty();
        (await context.Activities.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Card_columns_are_dropped_and_the_order_keeps_its_other_fields()
    {
        await using var context = SqlServerFixture.CreateContext(sql.NewDatabaseConnectionString());
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(AddOrderCorrelationId);
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO [Orders] ([UserName],[TotalPrice],[FirstName],[LastName],[EmailAddress],[AddressLine],[Country],
                [State],[ZipCode],[CardName],[CardNumber],[Expiration],[Cvv],[PaymentMethod],[CorrelationId],
                [CreatedBy],[CreatedDate],[LastModifiedBy],[LastModifiedDate])
            VALUES ('alice', 12.50, 'Alice', 'Smith', 'alice@example.com', '1 Test Street', 'VN',
                'HCM', '700000', 'Alice Smith', '4111111111111111', '12/30', '123', 1, 'checkout-1',
                'creator', '2026-01-02', 'editor', '2026-01-03')
            """);
        var before = await OrderRowAsync(context);
        before.Keys.ShouldBe(CardColumns.Union(before.Keys), ignoreOrder: true);
        before.Values.ShouldNotContain((string?)null);

        await migrator.MigrateAsync();

        var after = await OrderRowAsync(context);
        after.ShouldBe(before.Where(column => !CardColumns.Contains(column.Key)), ignoreOrder: true);
        (await context.Orders.SingleAsync()).EmailAddress.ShouldBe("alice@example.com");

        // Down restores the columns. The data is gone.
        await migrator.MigrateAsync(AddOrderCorrelationId);
        var restored = await OrderRowAsync(context);
        restored.Keys.ShouldBe(before.Keys, ignoreOrder: true);
        foreach (var column in CardColumns)
            restored[column].ShouldBeNull();
        restored["EmailAddress"].ShouldBe("alice@example.com");

        await migrator.MigrateAsync();
        (await OrderRowAsync(context)).ShouldBe(after, ignoreOrder: true);
    }

    [Fact]
    public async Task Startup_migration_seeds_once_and_can_run_again()
    {
        using var host = BuildHost(sql.NewDatabaseConnectionString());

        for (var i = 0; i < 2; i++)
            await host.MigrateDatabaseAsync<OrderContext>((context, services, ct) =>
                OrderContextSeed.SeedAsync(context,
                    services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<OrderContextSeed>>(), ct));

        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderContext>();
        (await db.Orders.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Startup_migration_fails_fast_on_non_transient_errors()
    {
        using var host = BuildHost(sql.NewDatabaseConnectionString());
        var attempts = 0;

        await Should.ThrowAsync<InvalidOperationException>(() =>
            host.MigrateDatabaseAsync<OrderContext>((_, _, _) =>
            {
                attempts++;
                throw new InvalidOperationException("boom");
            }));

        attempts.ShouldBe(1);
    }

    [Fact]
    public async Task Startup_migration_that_does_not_fit_the_database_is_not_retried()
    {
        var connectionString = sql.NewDatabaseConnectionString();
        await using (var context = SqlServerFixture.CreateContext(connectionString))
        {
            await context.GetService<IRelationalDatabaseCreator>().CreateAsync();
            await context.Database.ExecuteSqlRawAsync("CREATE TABLE [Orders] ([Id] int)");
        }

        using var host = BuildHost(connectionString);

        // With retries this takes 150 seconds.
        var error = await Should.ThrowAsync<SqlException>(() =>
            host.MigrateDatabaseAsync<OrderContext>((_, _, _) => Task.CompletedTask)
                .WaitAsync(TimeSpan.FromSeconds(20)));
        error.Number.ShouldBe(2714);
    }

    private static IHost BuildHost(string connectionString)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:OrderingConnectionString"] = connectionString
        });
        builder.Services.AddInfraServices(builder.Configuration);
        return builder.Build();
    }

    /// <summary>All columns of the only order, read without the EF model.</summary>
    private static async Task<Dictionary<string, string?>> OrderRowAsync(OrderContext context)
    {
        await using var connection = new SqlConnection(context.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT * FROM [Orders]", connection);
        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).ShouldBeTrue();
        var row = Enumerable.Range(0, reader.FieldCount)
            .ToDictionary(reader.GetName, i => reader.IsDBNull(i) ? null : reader.GetValue(i).ToString());
        (await reader.ReadAsync()).ShouldBeFalse();
        return row;
    }

    private static async Task<List<string>> TablesAsync(OrderContext context) =>
        await context.Database
            .SqlQueryRaw<string>("SELECT TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE'")
            .ToListAsync();

    // Verbatim copy of the DDL the removed OrderContextSeed.EnsureActivitiesTableExistsAsync ran.
    private const string LegacyActivitiesDdl = @"
        IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Activities]') AND type in (N'U'))
        BEGIN
            CREATE TABLE [dbo].[Activities] (
                [Id] int IDENTITY(1,1) NOT NULL,
                [EventId] uniqueidentifier NOT NULL,
                [ActivityType] nvarchar(50) NOT NULL,
                [EntityType] nvarchar(50) NOT NULL,
                [EntityId] nvarchar(100) NOT NULL,
                [Title] nvarchar(200) NOT NULL,
                [Description] nvarchar(500) NULL,
                [Actor] nvarchar(100) NULL,
                [SourceService] nvarchar(50) NOT NULL,
                [Metadata] nvarchar(max) NULL,
                [OccurredAt] datetime2 NOT NULL,
                [CreatedBy] nvarchar(max) NULL,
                [CreatedDate] datetime2 NULL,
                [LastModifiedBy] nvarchar(max) NULL,
                [LastModifiedDate] datetime2 NULL,
                CONSTRAINT [PK_Activities] PRIMARY KEY ([Id]),
                CONSTRAINT [UX_Activities_EventId] UNIQUE ([EventId])
            );

            CREATE INDEX [IX_Activities_CreatedDate] ON [dbo].[Activities] ([CreatedDate]);
            CREATE INDEX [IX_Activities_OccurredAt] ON [dbo].[Activities] ([OccurredAt]);
            CREATE INDEX [IX_Activities_ActivityType] ON [dbo].[Activities] ([ActivityType]);
            CREATE INDEX [IX_Activities_EntityType] ON [dbo].[Activities] ([EntityType]);
        END";
}
