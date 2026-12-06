using TicketRush.Modules.Catalog.Data;

namespace TicketRush.Modules.Catalog.Features.Events;

/// <summary>
/// What clients see of an event. A separate type from the entity, mapped by hand, so a new column on the entity is
/// never sent by accident. Left out on purpose: the organizer's user id (it would publish who runs which account)
/// and the market (the caller chose it). The version travels in the ETag header, not the body.
/// </summary>
internal sealed record EventResponse(
    Guid Id,
    Guid VenueId,
    string Name,
    string? Description,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string TimeZone,
    string Status,
    IReadOnlyList<PricingTierResponse> Tiers);

internal sealed record PricingTierResponse(Guid Id, Guid SectionId, string Name, decimal Price, string Currency);

/// <summary>A response body and the ETag to send with it.</summary>
internal sealed record Versioned<T>(T Body, string ETag);

internal static class EventMapping
{
    public static EventResponse ToResponse(this Event evt) => new(
        evt.Id,
        evt.VenueId,
        evt.Name,
        evt.Description,
        evt.StartsAt,
        evt.EndsAt,
        evt.TimeZone,
        evt.Status.ToString(),
        [.. evt.Tiers.OrderBy(tier => tier.Name, StringComparer.Ordinal).ThenBy(tier => tier.Id).Select(ToResponse)]);

    public static PricingTierResponse ToResponse(this PricingTier tier) =>
        new(tier.Id, tier.SectionId, tier.Name, tier.Price, tier.Currency);

    public static Versioned<EventResponse> ToVersionedResponse(this Event evt) =>
        new(evt.ToResponse(), BuildingBlocks.Http.ETags.For(evt.Version));
}
