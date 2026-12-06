using TicketRush.Modules.Catalog.Data;

namespace TicketRush.Modules.Catalog.Features.Venues;

internal sealed record VenueResponse(Guid Id, string Name, string City, string AddressLine, string Status, int TotalSeats);

internal sealed record SeatMapResponse(Guid VenueId, int TotalSeats, IReadOnlyList<SectionResponse> Sections);

internal sealed record SectionResponse(Guid Id, string Name, IReadOnlyList<RowResponse> Rows);

internal sealed record RowResponse(Guid Id, string Label, IReadOnlyList<SeatResponse> Seats);

internal sealed record SeatResponse(Guid Id, int Number);

internal static class VenueMapping
{
    public static VenueResponse ToResponse(this Venue venue) => new(
        venue.Id, venue.Name, venue.City, venue.AddressLine, venue.Status.ToString(), venue.SeatMap?.TotalSeats ?? 0);
}
