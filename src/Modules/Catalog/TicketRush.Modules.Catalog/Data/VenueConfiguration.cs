using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TicketRush.Modules.Catalog.Data;

internal sealed class VenueConfiguration : IEntityTypeConfiguration<Venue>
{
    public void Configure(EntityTypeBuilder<Venue> builder)
    {
        builder.ToTable("venues");
        builder.HasKey(venue => venue.Id);

        builder.Property(venue => venue.Name).HasMaxLength(CatalogRules.MaxVenueNameLength);
        builder.Property(venue => venue.City).HasMaxLength(CatalogRules.MaxCityLength);
        builder.Property(venue => venue.AddressLine).HasMaxLength(CatalogRules.MaxAddressLength);
        builder.Property(venue => venue.Status).HasConversion<string>().HasMaxLength(CatalogRules.StatusLength);

        // The public list: one market's published venues by name. market_id first (ADR-0011): every query has it.
        builder.HasIndex(venue => new { venue.MarketId, venue.Status, venue.Name });

        builder.HasOne(venue => venue.SeatMap)
            .WithOne()
            .HasForeignKey<SeatMap>(map => map.VenueId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(venue => venue.Version).HasColumnName("xmin").IsRowVersion();
    }
}
