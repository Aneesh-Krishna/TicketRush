using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.Modules.Catalog.Data;

/// <summary>A venue's layout: sections, each with rows, each with seats. One per venue.</summary>
internal sealed class SeatMap : IMarketScoped
{
    public Guid Id { get; init; }

    public string MarketId { get; private set; } = "";

    public Guid VenueId { get; init; }

    /// <summary>Sum of the seats below. Stored so a venue page doesn't count 50,000 rows.</summary>
    public int TotalSeats { get; init; }

    public List<Section> Sections { get; init; } = [];
}

/// <summary>A priced area of the venue ("Stalls", "Balcony"). Pricing tiers are per section.</summary>
internal sealed class Section : IMarketScoped
{
    public Guid Id { get; init; }

    public string MarketId { get; private set; } = "";

    public Guid SeatMapId { get; init; }

    public SeatMap? SeatMap { get; init; }

    public required string Name { get; init; }

    /// <summary>Display order within the seat map, from 0, in the order the admin sent them.</summary>
    public int Position { get; init; }

    public List<SeatRow> Rows { get; init; } = [];
}

/// <summary>A row of seats in a section ("A", "AA", "12").</summary>
internal sealed class SeatRow : IMarketScoped
{
    public Guid Id { get; init; }

    public string MarketId { get; private set; } = "";

    public Guid SectionId { get; init; }

    public required string Label { get; init; }

    public int Position { get; init; }

    public List<Seat> Seats { get; init; } = [];
}

/// <summary>
/// One physical seat: a row of its own in <c>catalog.seats</c>, never a count or a JSON blob. Phase 2's
/// <c>booking.seat_inventory(event_id, seat_id, status, ...)</c> holds one row per (event, seat), keyed by this id, so
/// a seat can be held and sold on its own.
/// </summary>
internal sealed class Seat : IMarketScoped
{
    public Guid Id { get; init; }

    public string MarketId { get; private set; } = "";

    public Guid RowId { get; init; }

    /// <summary>1..n within the row.</summary>
    public int Number { get; init; }
}
