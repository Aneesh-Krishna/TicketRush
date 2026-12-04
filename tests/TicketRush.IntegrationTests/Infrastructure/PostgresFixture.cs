using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Respawn;
using Respawn.Graph;

using Testcontainers.PostgreSql;

namespace TicketRush.IntegrationTests.Infrastructure;

/// <summary>
/// Starts one Postgres container for the whole test run (registered with [assembly: AssemblyFixture]),
/// applies the migrations once, and resets the data between tests with Respawn.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // Same image as the AppHost (src/Aspire/TicketRush.AppHost/AppHost.cs), so tests run on the real engine and extensions.
    private const string PostgresImage = "pgvector/pgvector:pg17";

    // EF Core's record of applied migrations. Wiping it would make the schema look un-migrated.
    private const string MigrationsHistoryTable = "__EFMigrationsHistory";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(PostgresImage)
        .WithDatabase("ticketrush")
        .Build();

    // Null while the schema has no tables to reset (Respawn refuses an empty database).
    private Respawner? _respawner;

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        // Testcontainers waits until Postgres accepts connections: no sleeps needed.
        await _container.StartAsync(TestContext.Current.CancellationToken);

        await ApplyMigrationsAsync();

        // Build the Respawner once, after migrations: the schema doesn't change during the run,
        // so the table list and delete order it computes stay valid for every reset.
        await using NpgsqlConnection connection = await OpenConnectionAsync(TestContext.Current.CancellationToken);
        if (await HasTablesToResetAsync(connection, TestContext.Current.CancellationToken))
        {
            _respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
            {
                DbAdapter = DbAdapter.Postgres,
                TablesToIgnore = [new Table(MigrationsHistoryTable)], // no schema given: ignored in every module's schema
            });
        }
    }

    /// <summary>Deletes all data (but keeps the schema and migration history). Call before each test.</summary>
    public async Task ResetDatabaseAsync(CancellationToken cancellationToken)
    {
        if (_respawner is null)
        {
            return;
        }

        await using NpgsqlConnection connection = await OpenConnectionAsync(cancellationToken);
        await _respawner.ResetAsync(connection);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    // Migrates every DbContext the Api registers, so a new module's migrations are picked up with no change here.
    private async Task ApplyMigrationsAsync()
    {
        await using TicketRushApiFactory factory = new(ConnectionString);
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();

        foreach (Type dbContextType in factory.DbContextTypes)
        {
            DbContext dbContext = (DbContext)scope.ServiceProvider.GetRequiredService(dbContextType);
            await dbContext.Database.MigrateAsync(TestContext.Current.CancellationToken);
        }
    }

    private async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        NpgsqlConnection connection = new(ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    // Same filter Respawn applies: user tables outside the system schemas, minus the migration history.
    private static async Task<bool> HasTablesToResetAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            SELECT EXISTS (
                SELECT 1 FROM information_schema.tables
                WHERE table_type = 'BASE TABLE'
                  AND table_schema NOT IN ('pg_catalog', 'information_schema')
                  AND table_name <> @historyTable)
            """,
            connection);
        command.Parameters.AddWithValue("historyTable", MigrationsHistoryTable);

        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
