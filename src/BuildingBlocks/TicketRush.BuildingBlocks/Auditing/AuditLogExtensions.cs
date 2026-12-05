using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using TicketRush.BuildingBlocks.Persistence;

namespace TicketRush.BuildingBlocks.Auditing;

public static class AuditLogExtensions
{
    /// <summary>
    /// Registers <see cref="IAuditLog"/> and the audit schema's DbContext (so the migrator migrates it too).
    /// Needs an NpgsqlDataSource from the host.
    /// </summary>
    public static IServiceCollection AddAuditLog(this IServiceCollection services)
    {
        services.AddModuleDbContext<AuditDbContext>(AuditDbContext.Schema);
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IAuditLog, EfAuditLog>();
        return services;
    }
}
