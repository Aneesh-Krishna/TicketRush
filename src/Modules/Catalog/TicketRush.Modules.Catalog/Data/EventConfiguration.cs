using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TicketRush.Modules.Catalog.Data;

internal sealed class EventConfiguration : IEntityTypeConfiguration<Event>, IEntityTypeConfiguration<PricingTier>
{
    public void Configure(EntityTypeBuilder<Event> builder)
    {
        builder.ToTable("events");
        builder.HasKey(evt => evt.Id);

        builder.Property(evt => evt.Name).HasMaxLength(CatalogRules.MaxEventNameLength);
        builder.Property(evt => evt.Description).HasMaxLength(CatalogRules.MaxDescriptionLength);
        builder.Property(evt => evt.TimeZone).HasMaxLength(CatalogRules.MaxTimeZoneLength);
        builder.Property(evt => evt.Status).HasConversion<string>().HasMaxLength(CatalogRules.StatusLength);

        // The public list: one market's published events in start order.
        builder.HasIndex(evt => new { evt.MarketId, evt.Status, evt.StartsAt });

        // "My events" for an organizer (and the ownership column every write checks).
        builder.HasIndex(evt => new { evt.MarketId, evt.OrganizerId });

        // An event keeps its venue: a venue with events can't be deleted from under them.
        builder.HasOne(evt => evt.Venue)
            .WithMany()
            .HasForeignKey(evt => evt.VenueId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(evt => evt.Tiers)
            .WithOne()
            .HasForeignKey(tier => tier.EventId)
            .OnDelete(DeleteBehavior.Cascade);

        // Optimistic concurrency. uint + IsRowVersion = Npgsql maps it to Postgres's xmin system column (the id of
        // the transaction that last wrote the row; it changes on every UPDATE, and migrations never create it). EF
        // Core reads it with the row and adds "AND xmin = @original" to every UPDATE and DELETE: if another
        // transaction wrote the row in between, nothing matches and SaveChanges throws DbUpdateConcurrencyException.
        // Named explicitly because the snake_case convention would otherwise call it "version".
        builder.Property(evt => evt.Version).HasColumnName("xmin").IsRowVersion();
    }

    public void Configure(EntityTypeBuilder<PricingTier> builder)
    {
        builder.ToTable("pricing_tiers");
        builder.HasKey(tier => tier.Id);

        builder.Property(tier => tier.Name).HasMaxLength(CatalogRules.MaxTierNameLength);
        builder.Property(tier => tier.Price).HasPrecision(CatalogRules.PricePrecision, CatalogRules.PriceScale);
        builder.Property(tier => tier.Currency).HasMaxLength(CatalogRules.CurrencyLength).IsFixedLength();

        // One price per section per event. The handler checks first; this index settles a race between two requests.
        builder.HasIndex(tier => new { tier.EventId, tier.SectionId }).IsUnique();

        // A section that has prices can't disappear (seat maps are immutable anyway; this keeps it that way).
        builder.HasOne(tier => tier.Section)
            .WithMany()
            .HasForeignKey(tier => tier.SectionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
