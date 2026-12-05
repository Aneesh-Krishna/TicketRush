using Microsoft.EntityFrameworkCore.Design;

using TicketRush.BuildingBlocks.Persistence;

namespace TicketRush.Modules.Identity.Data;

/// <summary>
/// Lets `dotnet ef` build <see cref="IdentityDbContext"/> without starting the Api:
/// <c>dotnet ef migrations add &lt;Name&gt; -p src/Modules/Identity/TicketRush.Modules.Identity -c IdentityDbContext -o Data/Migrations</c>
/// </summary>
internal sealed class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args) =>
        new(ModuleDbContextExtensions.CreateDesignTimeOptions<IdentityDbContext>(IdentityDbContext.Schema));
}
