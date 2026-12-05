using System.Security.Cryptography;

using DotNet.Testcontainers.Builders;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Respawn;
using Respawn.Graph;

using Testcontainers.PostgreSql;

using TicketRush.BuildingBlocks.Persistence;

namespace TicketRush.IntegrationTests.Infrastructure;

/// <summary>
/// Starts one Postgres container for the whole test run (registered with [assembly: AssemblyFixture]), set up
/// exactly like the AppHost's: the same image and the same postgres-init scripts, so the same database, roles,
/// schemas and grants. Migrations are applied once as the migrator role; the Api under test connects as the app
/// role; data is reset between tests with Respawn.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string DatabaseName = "ticketrush";
    public const string MigratorRole = "ticketrush_migrator";
    public const string AppRole = "ticketrush_app";

    // Same image as the AppHost (src/Aspire/TicketRush.AppHost/AppHost.cs), so tests run on the real engine and extensions.
    private const string PostgresImage = "pgvector/pgvector:pg17";

    // Copied from src/Aspire/TicketRush.AppHost/postgres-init by this project's .csproj.
    private const string InitScriptsFolder = "postgres-init";

    // EF Core's record of applied migrations. Wiping it would make the schema look un-migrated.
    private const string MigrationsHistoryTable = ModuleDbContextExtensions.MigrationsHistoryTable;

    // New for every run, so no password is committed and nothing depends on a particular value.
    private readonly string _migratorPassword = RandomNumberGenerator.GetHexString(32);
    private readonly string _appPassword = RandomNumberGenerator.GetHexString(32);

    private readonly PostgreSqlContainer _container;

    // Null while the schema has no tables to reset (Respawn refuses an empty database).
    private Respawner? _respawner;

    public PostgresFixture()
    {
        _container = new PostgreSqlBuilder(PostgresImage)
            // Same server settings as the AppHost (its WithArgs), so pg_stat_statements collects here too.
            .WithCommand(
                "-c", "shared_preload_libraries=pg_stat_statements,auto_explain",
                "-c", "pg_stat_statements.track=all",
                "-c", "auto_explain.log_min_duration=50ms",
                "-c", "auto_explain.log_analyze=on")
            .WithResourceMapping(
                DirectoryPath.Of(Path.Combine(AppContext.BaseDirectory, InitScriptsFolder)),
                DirectoryPath.Of("/docker-entrypoint-initdb.d/"))
            .WithEnvironment("TICKETRUSH_DATABASE", DatabaseName)
            .WithEnvironment("TICKETRUSH_MIGRATOR_PASSWORD", _migratorPassword)
            .WithEnvironment("TICKETRUSH_APP_PASSWORD", _appPassword)
            // Ready = a real TCP connection from here succeeds. During init, Postgres runs a temporary server on a
            // Unix socket only, so this can't pass before the init scripts have finished.
            .WithWaitStrategy(Wait.ForUnixContainer().UntilDatabaseIsAvailable(NpgsqlFactory.Instance))
            .Build();
    }

    /// <summary>The Api's connection string: role ticketrush_app (data only, no DDL), as in the AppHost.</summary>
    public string ConnectionString => ForRole(AppRole, _appPassword);

    /// <summary>Role ticketrush_migrator: owns the schemas. Used to apply migrations, as TicketRush.MigrationService does.</summary>
    public string MigratorConnectionString => ForRole(MigratorRole, _migratorPassword);

    /// <summary>The superuser. Only for test plumbing (Respawn) and for inspecting the catalog.</summary>
    public string AdminConnectionString =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = DatabaseName }.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        // Testcontainers waits until Postgres accepts connections: no sleeps needed.
        await _container.StartAsync(TestContext.Current.CancellationToken);

        await ApplyMigrationsAsync();

        // Build the Respawner once, after migrations: the schema doesn't change during the run,
        // so the table list and delete order it computes stay valid for every reset.
        // As the superuser: the app role can't DELETE from the audit log, by design.
        await using NpgsqlConnection connection = await OpenConnectionAsync(AdminConnectionString, TestContext.Current.CancellationToken);
        if (await HasTablesToResetAsync(connection, TestContext.Current.CancellationToken))
        {
            _respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
            {
                DbAdapter = DbAdapter.Postgres,
                TablesToIgnore =
                [
                    new Table(MigrationsHistoryTable), // no schema given: ignored in every module's schema

                    // Reference data seeded by migrations (HasData): it exists in every real database, so it stays.
                    new Table("identity", "roles"),
                ],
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

        await using NpgsqlConnection connection = await OpenConnectionAsync(AdminConnectionString, cancellationToken);
        await _respawner.ResetAsync(connection);
    }

    /// <summary>An open connection as <paramref name="connectionString"/>'s role. Dispose it.</summary>
    public static async Task<NpgsqlConnection> OpenConnectionAsync(string connectionString, CancellationToken cancellationToken)
    {
        NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    // The same path as TicketRush.MigrationService: every IModuleDatabase the Api registers, as the migrator role.
    // A new module's migrations are picked up with no change here.
    private async Task ApplyMigrationsAsync()
    {
        await using TicketRushApiFactory factory = new(MigratorConnectionString);

        foreach (IModuleDatabase database in factory.Services.GetServices<IModuleDatabase>())
        {
            await database.MigrateAsync(factory.Services, TestContext.Current.CancellationToken);
        }
    }

    private string ForRole(string role, string password) =>
        new NpgsqlConnectionStringBuilder(AdminConnectionString) { Username = role, Password = password }.ConnectionString;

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
