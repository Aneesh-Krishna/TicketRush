using Microsoft.EntityFrameworkCore.Design;

using TicketRush.BuildingBlocks.Markets;
using TicketRush.BuildingBlocks.Persistence;

namespace TicketRush.Modules.Catalog.Data;

/// <summary>
/// Lets `dotnet ef` build <see cref="CatalogDbContext"/> without starting the Api:
/// <c>dotnet ef migrations add &lt;Name&gt; -p src/Modules/Catalog/TicketRush.Modules.Catalog -c CatalogDbContext -o Data/Migrations</c>
/// </summary>
internal sealed class CatalogDbContextFactory : IDesignTimeDbContextFactory<CatalogDbContext>
{
    public CatalogDbContext CreateDbContext(string[] args) =>
        new(ModuleDbContextExtensions.CreateDesignTimeOptions<CatalogDbContext>(CatalogDbContext.Schema), new MarketContext()); // no market: design time only builds the model
}
