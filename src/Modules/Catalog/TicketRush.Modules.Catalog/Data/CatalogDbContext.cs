using Microsoft.EntityFrameworkCore;

using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.Modules.Catalog.Data;

/// <summary>
/// The Catalog module's DbContext: everything it stores lives in the "catalog" schema, and nothing outside this module can
/// see this type. Other modules get Catalog data through TicketRush.Modules.Catalog.Contracts, never through this context.
/// Catalog data belongs to markets: entities that implement <see cref="IMarketScoped"/> are filtered to the request's market
/// and stamped with it on insert (ADR-0011).
/// </summary>
internal sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options, IMarketContext market)
    : DbContext(options), IMarketScopedDbContext
{
    public const string Schema = "catalog";

    /// <summary>Read by the market query filter on every query (see ApplyMarketQueryFilters). Must stay a member of this context.</summary>
    public string? CurrentMarket => market.Current;

    public DbSet<Venue> Venues => Set<Venue>();

    public DbSet<SeatMap> SeatMaps => Set<SeatMap>();

    public DbSet<Section> Sections => Set<Section>();

    public DbSet<SeatRow> SeatRows => Set<SeatRow>();

    public DbSet<Seat> Seats => Set<Seat>();

    public DbSet<Event> Events => Set<Event>();

    public DbSet<PricingTier> PricingTiers => Set<PricingTier>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        // Entities go here as the module gains features: one IEntityTypeConfiguration<T> per entity, next to it.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CatalogDbContext).Assembly);

        // Last, so it sees every entity configured above.
        modelBuilder.ApplyMarketQueryFilters(this);
    }
}
