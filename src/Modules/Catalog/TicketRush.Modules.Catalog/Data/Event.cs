using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.Modules.Catalog.Data;

/// <summary>
/// Something people buy tickets for: at one venue, owned by one organizer. The aggregate root of its pricing tiers:
/// every change to a tier also changes the event row, so the event's <see cref="Version"/> (and ETag) covers the tiers.
/// </summary>
internal sealed class Event : IMarketScoped
{
    public Guid Id { get; init; }

    public string MarketId { get; private set; } = "";

    /// <summary>
    /// The user who created it: the <c>sub</c> claim of their access token. Catalog never looks the user up (it has no
    /// access to Identity's data); it only compares this with the caller's <c>sub</c> (EventOwnerAuthorizationHandler).
    /// </summary>
    public Guid OrganizerId { get; init; }

    public Guid VenueId { get; init; }

    public Venue? Venue { get; init; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>When it starts, in UTC (offset zero; Postgres timestamptz).</summary>
    public DateTimeOffset StartsAt { get; set; }

    public DateTimeOffset EndsAt { get; set; }

    /// <summary>IANA time zone the event happens in, e.g. <c>Asia/Kolkata</c>: clients show local times with it.</summary>
    public required string TimeZone { get; set; }

    public PublicationStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>xmin: the optimistic concurrency token, sent to clients as the ETag.</summary>
    public uint Version { get; init; }

    public List<PricingTier> Tiers { get; init; } = [];
}

/// <summary>The price of every seat in one section, for one event.</summary>
internal sealed class PricingTier : IMarketScoped
{
    public Guid Id { get; init; }

    public string MarketId { get; private set; } = "";

    public Guid EventId { get; init; }

    public Guid SectionId { get; init; }

    public Section? Section { get; init; }

    public required string Name { get; set; }

    /// <summary>numeric(12,2): exact, never a float. Money is always a decimal with its currency next to it.</summary>
    public decimal Price { get; set; }

    /// <summary>ISO 4217 code. Must be the market's currency.</summary>
    public required string Currency { get; set; }
}
