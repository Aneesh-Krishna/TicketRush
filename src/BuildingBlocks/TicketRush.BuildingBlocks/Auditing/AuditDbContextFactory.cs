using Microsoft.EntityFrameworkCore.Design;

using TicketRush.BuildingBlocks.Persistence;

namespace TicketRush.BuildingBlocks.Auditing;

/// <summary>
/// Lets `dotnet ef` build <see cref="AuditDbContext"/> without starting a host:
/// <c>dotnet ef migrations add &lt;Name&gt; -p src/BuildingBlocks/TicketRush.BuildingBlocks -c AuditDbContext -o Auditing/Migrations</c>
/// </summary>
internal sealed class AuditDbContextFactory : IDesignTimeDbContextFactory<AuditDbContext>
{
    public AuditDbContext CreateDbContext(string[] args) =>
        new(ModuleDbContextExtensions.CreateDesignTimeOptions<AuditDbContext>(AuditDbContext.Schema));
}
