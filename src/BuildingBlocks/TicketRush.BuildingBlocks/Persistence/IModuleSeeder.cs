namespace TicketRush.BuildingBlocks.Persistence;

/// <summary>
/// Data a module needs before the Api starts that a migration can't hold, because it depends on configuration or
/// needs the module's services (hashing a password, for example). TicketRush.MigrationService runs every registered
/// seeder after all migrations are applied. Seeders must be idempotent: the migrator runs on every start.
/// Fixed reference data (lookup rows, role names) belongs in a migration (<c>HasData</c>) instead.
/// </summary>
public interface IModuleSeeder
{
    /// <summary>For logs.</summary>
    string Name { get; }

    /// <summary>Seeds, in a scope of its own.</summary>
    Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken);
}
