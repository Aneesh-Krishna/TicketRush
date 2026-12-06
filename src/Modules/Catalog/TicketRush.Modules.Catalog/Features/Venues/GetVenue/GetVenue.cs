using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

using TicketRush.BuildingBlocks.Http;
using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Catalog.Data;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Catalog.Features.Venues.GetVenue;

/// <summary>
/// One venue, and its seat map. Published venues are public. A draft is visible to admins only; to everyone else it
/// is a 404, exactly like an id that doesn't exist.
/// </summary>
internal sealed class GetVenueHandler(CatalogDbContext db, IAuthorizationService authorization)
{
    public async Task<Result<VenueResponse>> GetVenueAsync(Guid venueId, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        Venue? venue = await db.Venues
            .TagWith("Catalog.GetVenue")
            .AsNoTracking()
            .Include(v => v.SeatMap)
            .SingleOrDefaultAsync(v => v.Id == venueId, cancellationToken);

        return venue is not null && await CanSeeAsync(venue.Status, user) ? venue.ToResponse() : CatalogErrors.VenueNotFound;
    }

    public async Task<Result<SeatMapResponse>> GetSeatMapAsync(Guid venueId, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var venue = await db.Venues
            .TagWith("Catalog.GetSeatMap.Venue")
            .Where(v => v.Id == venueId)
            .Select(v => new { v.Status, TotalSeats = v.SeatMap == null ? 0 : v.SeatMap.TotalSeats })
            .SingleOrDefaultAsync(cancellationToken);

        if (venue is null || !await CanSeeAsync(venue.Status, user))
        {
            return CatalogErrors.VenueNotFound;
        }

        // Split query: one SELECT per level (sections, rows, seats) instead of one wide join that repeats every
        // section and row on each of up to 100,000 seat lines.
        List<SectionResponse> sections = await db.Sections
            .TagWith("Catalog.GetSeatMap")
            .AsSplitQuery()
            .Where(section => section.SeatMap!.VenueId == venueId)
            .OrderBy(section => section.Position)
            .Select(section => new SectionResponse(
                section.Id,
                section.Name,
                section.Rows
                    .OrderBy(row => row.Position)
                    .Select(row => new RowResponse(
                        row.Id,
                        row.Label,
                        row.Seats.OrderBy(seat => seat.Number).Select(seat => new SeatResponse(seat.Id, seat.Number)).ToList()))
                    .ToList()))
            .ToListAsync(cancellationToken);

        return new SeatMapResponse(venueId, venue.TotalSeats, sections);
    }

    private async Task<bool> CanSeeAsync(PublicationStatus status, ClaimsPrincipal user) =>
        status == PublicationStatus.Published || (await authorization.AuthorizeAsync(user, AppPolicies.Admin)).Succeeded;
}

internal static class GetVenueEndpoints
{
    public static IEndpointRouteBuilder MapGetVenue(this IEndpointRouteBuilder venues)
    {
        // Public: venue pages are part of browsing events before signing up. Drafts stay hidden (handler), and the
        // public rate limit bounds scraping.
        venues.MapGet("/{venueId:guid}", async Task<Results<Ok<VenueResponse>, ProblemHttpResult>> (
                Guid venueId, GetVenueHandler handler, ClaimsPrincipal user, CancellationToken cancellationToken) =>
            {
                Result<VenueResponse> result = await handler.GetVenueAsync(venueId, user, cancellationToken);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Public)
            .WithName("GetVenue")
            .WithSummary("A published venue. Drafts are visible to admins only (404 for everyone else).");

        // Public for the same reason: buyers look at the seat map before choosing tickets.
        venues.MapGet("/{venueId:guid}/seat-map", async Task<Results<Ok<SeatMapResponse>, ProblemHttpResult>> (
                Guid venueId, GetVenueHandler handler, ClaimsPrincipal user, CancellationToken cancellationToken) =>
            {
                Result<SeatMapResponse> result = await handler.GetSeatMapAsync(venueId, user, cancellationToken);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Public)
            .WithName("GetSeatMap")
            .WithSummary("A published venue's sections, rows and seats (with the seat ids bookings will use).");

        return venues;
    }
}
