using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.Modules.Catalog.Data;

/// <summary>
/// A place where events happen, in one market. Created by an admin together with its <see cref="SeatMap"/> (the seat
/// map can't be edited afterwards: Phase 2's seat inventory points at its seats). Anyone can read it once published.
/// </summary>
internal sealed class Venue : IMarketScoped
{
    public Guid Id { get; init; }

    /// <summary>Stamped by MarketSaveChangesInterceptor on insert. Never set by a request.</summary>
    public string MarketId { get; private set; } = "";

    public required string Name { get; set; }

    public required string City { get; set; }

    public required string AddressLine { get; set; }

    public PublicationStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>xmin: the optimistic concurrency token (see EventConfiguration for how it works).</summary>
    public uint Version { get; init; }

    public SeatMap? SeatMap { get; set; }
}
