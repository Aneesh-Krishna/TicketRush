using System.Diagnostics;

using TicketRush.BuildingBlocks.Persistence;

namespace TicketRush.MigrationService;

/// <summary>Migrates every registered <see cref="IModuleDatabase"/>, one after the other, then stops the process.</summary>
internal sealed partial class MigrationWorker(
    IServiceProvider services,
    IEnumerable<IModuleDatabase> databases,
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

    [LoggerMessage(Level = LogLevel.Information, Message = "All migrations applied")]
    private partial void LogCompleted();

    [LoggerMessage(Level = LogLevel.Critical, Message = "Migration failed; the Api will not start")]
    private partial void LogFailed(Exception exception);
}
