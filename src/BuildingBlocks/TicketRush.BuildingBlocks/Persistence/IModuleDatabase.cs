using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace TicketRush.BuildingBlocks.Persistence;

/// <summary>
/// One module's database (its DbContext and schema), seen from outside the module. DbContexts are internal,
/// so this is how TicketRush.MigrationService (and the integration tests) migrate every module without
/// referencing their types. Registered by <see cref="ModuleDbContextExtensions.AddModuleDbContext{TContext}"/>.
/// </summary>
public interface IModuleDatabase
{
    /// <summary>The DbContext's type name, for logs.</summary>
    string Name { get; }

    /// <summary>The Postgres schema the module owns.</summary>
    string Schema { get; }

    /// <summary>The (internal) DbContext type. Resolve it from a scope to check how every module's context is configured.</summary>
    Type ContextType { get; }

    /// <summary>Applies the module's pending migrations, in a scope of its own.</summary>
    Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken);
}

internal sealed class ModuleDatabase<TContext>(string schema) : IModuleDatabase
    where TContext : DbContext
{
    public string Name => typeof(TContext).Name;

    public string Schema => schema;

    public Type ContextType => typeof(TContext);

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        TContext dbContext = scope.ServiceProvider.GetRequiredService<TContext>();

        // EF Core takes a database lock while migrating, so two migrators started at once can't both apply the same
        // migration. It also refuses to run if the model has changes no migration covers (PendingModelChangesWarning).
        await dbContext.Database.MigrateAsync(cancellationToken);
    }
}
