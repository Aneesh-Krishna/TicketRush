using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TicketRush.Modules.Catalog.Data;

internal sealed class SeatMapConfiguration :
    IEntityTypeConfiguration<SeatMap>,
    IEntityTypeConfiguration<Section>,
    IEntityTypeConfiguration<SeatRow>,
    IEntityTypeConfiguration<Seat>
{
    public void Configure(EntityTypeBuilder<SeatMap> builder)
    {
        builder.ToTable("seat_maps");
        builder.HasKey(map => map.Id);
        builder.HasIndex(map => map.VenueId).IsUnique(); // one seat map per venue

        builder.HasMany(map => map.Sections)
            .WithOne(section => section.SeatMap)
            .HasForeignKey(section => section.SeatMapId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<Section> builder)
    {
        builder.ToTable("sections");
        builder.HasKey(section => section.Id);
        builder.Property(section => section.Name).HasMaxLength(CatalogRules.MaxSectionNameLength);
        builder.HasIndex(section => new { section.SeatMapId, section.Name }).IsUnique();

        builder.HasMany(section => section.Rows)
            .WithOne()
            .HasForeignKey(row => row.SectionId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<SeatRow> builder)
    {
        builder.ToTable("seat_rows");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Label).HasMaxLength(CatalogRules.MaxRowLabelLength);
        builder.HasIndex(row => new { row.SectionId, row.Label }).IsUnique();

        builder.HasMany(row => row.Seats)
            .WithOne()
            .HasForeignKey(seat => seat.RowId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<Seat> builder)
    {
        builder.ToTable("seats");
        builder.HasKey(seat => seat.Id);

        // A seat number exists once per row. Also the index the seat map query walks (row -> its seats in order).
        builder.HasIndex(seat => new { seat.RowId, seat.Number }).IsUnique();
    }
}
