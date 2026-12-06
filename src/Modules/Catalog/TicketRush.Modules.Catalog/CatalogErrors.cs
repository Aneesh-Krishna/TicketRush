using TicketRush.BuildingBlocks.Results;

namespace TicketRush.Modules.Catalog;

/// <summary>Catalog's expected failures. Codes are stable: clients may switch on them.</summary>
internal static class CatalogErrors
{
    public static readonly Error VenueNotFound = Error.NotFound("catalog.venue_not_found", "Venue not found.");

    public static readonly Error VenueAlreadyPublished = Error.Conflict("catalog.venue_already_published", "The venue is already published.");

    /// <summary>
    /// The one answer for "no such event", "it's in another market" and "it's someone else's draft or write target".
    /// The same object every time, so the three responses are byte-for-byte identical and a caller can't tell which.
    /// </summary>
    public static readonly Error EventNotFound = Error.NotFound("catalog.event_not_found", "Event not found.");

    /// <summary>A request body names a venue that doesn't exist in this market or isn't published.</summary>
    public static readonly Error VenueUnavailable = Error.Validation("catalog.venue_unavailable", "No published venue has this id.");

    public static readonly Error EventPublished = Error.Conflict(
        "catalog.event_published", "The event is published: its pricing can't change and it can't be deleted.");

    public static readonly Error EventAlreadyPublished = Error.Conflict("catalog.event_already_published", "The event is already published.");

    public static readonly Error EventHasNoTiers = Error.Conflict("catalog.event_has_no_tiers", "Add at least one pricing tier before publishing.");

    public static readonly Error EventInPast = Error.Conflict("catalog.event_in_past", "An event that has already started can't be published.");

    public static readonly Error SectionNotInVenue = Error.Validation(
        "catalog.section_not_in_venue", "The section is not part of this event's venue.");

    public static readonly Error TierExists = Error.Conflict("catalog.tier_exists", "This section already has a pricing tier for this event.");

    public static readonly Error TierNotFound = Error.NotFound("catalog.tier_not_found", "Pricing tier not found.");

    public static Error CurrencyMismatch(string marketCurrency) => Error.Validation(
        "catalog.currency_mismatch", $"Prices in this market are in {marketCurrency}.");
}
