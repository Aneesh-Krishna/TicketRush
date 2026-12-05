using System.Diagnostics;

using TicketRush.BuildingBlocks.Persistence;

namespace TicketRush.MigrationService;

/// <summary>
/// Migrates every registered <see cref="IModuleDatabase"/>, one after the other, then runs every
/// <see cref="IModuleSeeder"/> (after all migrations, so a seeder can rely on every schema), then stops the process.
/// </summary>
internal sealed partial class MigrationWorker(
    IServiceProvider services,
    IEnumerable<IModuleDatabase> databases,
    IEnumerable<IModuleSeeder> seeders,
    IHostApplicationLifetime lifetime,
    ILogger<MigrationWorker> logger) : BackgroundService
{
    public const string ActivitySourceName = "TicketRush.MigrationService";

    private static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using Activity? activity = ActivitySource.StartActivity("Migrate databases", ActivityKind.Client);

        try
        {
            foreach (IModuleDatabase database in databases)
            {
                LogMigrating(database.Name, database.Schema);
                await database.MigrateAsync(services, stoppingToken);
            }

            foreach (IModuleSeeder seeder in seeders)
            {
                LogSeeding(seeder.Name);
                await seeder.SeedAsync(services, stoppingToken);
            }

            LogCompleted();
        }
        catch (Exception exception)
        {
            // A non-zero exit code is what stops the AppHost from starting the Api on a half-migrated database.
            activity?.AddException(exception);
            activity?.SetStatus(ActivityStatusCode.Error);
            LogFailed(exception);
            Environment.ExitCode = 1;
        }
        finally
        {
            lifetime.StopApplication();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Migrating {DbContext} (schema {Schema})")]
    private partial void LogMigrating(string dbContext, string schema);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeding {Seeder}")]
    private partial void LogSeeding(string seeder);

    [LoggerMessage(Level = LogLevel.Information, Message = "All migrations applied and seeders run")]
    private partial void LogCompleted();

    [LoggerMessage(Level = LogLevel.Critical, Message = "Migration failed; the Api will not start")]
    private partial void LogFailed(Exception exception);
}
