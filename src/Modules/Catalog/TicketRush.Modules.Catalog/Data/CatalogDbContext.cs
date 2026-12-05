using Microsoft.EntityFrameworkCore;

namespace TicketRush.Modules.Catalog.Data;

/// <summary>
/// The Catalog module's DbContext: everything it stores lives in the "catalog" schema, and nothing outside this module can
/// see this type. Other modules get Catalog data through TicketRush.Modules.Catalog.Contracts, never through this context.
/// </summary>
internal sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public const string Schema = "catalog";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        // Entities go here as the module gains features: one IEntityTypeConfiguration<T> per entity, next to it.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CatalogDbContext).Assembly);
    }
}
