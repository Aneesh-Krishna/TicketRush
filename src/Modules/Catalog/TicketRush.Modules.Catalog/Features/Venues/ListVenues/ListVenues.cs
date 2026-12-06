using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

using TicketRush.BuildingBlocks.Http;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Catalog.Common;
using TicketRush.Modules.Catalog.Data;

namespace TicketRush.Modules.Catalog.Features.Venues.ListVenues;

/// <summary>The current market's published venues, by name. Drafts never appear here, whoever asks.</summary>
internal sealed class ListVenuesHandler(CatalogDbContext db)
{
    public async Task<PagedResponse<VenueResponse>> HandleAsync(PageQuery query, CancellationToken cancellationToken)
    {
        IQueryable<Venue> published = db.Venues
            .TagWith("Catalog.ListVenues")
            .Where(venue => venue.Status == PublicationStatus.Published);

        int total = await published.CountAsync(cancellationToken);
        List<VenueResponse> items = await published
            .OrderBy(venue => venue.Name)
            .ThenBy(venue => venue.Id) // a unique tie-breaker, so a page boundary never repeats or skips a venue
            .Skip(query.Skip)
            .Take(query.PageSizeOrDefault)
            .Select(venue => new VenueResponse(
                venue.Id, venue.Name, venue.City, venue.AddressLine, venue.Status.ToString(),
                venue.SeatMap == null ? 0 : venue.SeatMap.TotalSeats))
            .ToListAsync(cancellationToken);

        return new PagedResponse<VenueResponse>(items, query.PageOrDefault, query.PageSizeOrDefault, total);
    }
}

internal static class ListVenuesEndpoint
{
    public static IEndpointRouteBuilder MapListVenues(this IEndpointRouteBuilder venues)
    {
        // Public: browsing venues needs no account. Paged (at most 100 a page) and rate limited per IP.
        venues.MapGet("/", async Task<Ok<PagedResponse<VenueResponse>>> (
                [AsParameters] PageQuery query, ListVenuesHandler handler, CancellationToken cancellationToken) =>
                TypedResults.Ok(await handler.HandleAsync(query, cancellationToken)))
            .WithRequestValidation<PageQuery>()
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Public)
            .WithName("ListVenues")
            .WithSummary("Published venues in this market, by name. ?page (from 1) and ?pageSize (1-100, default 20).");

        return venues;
    }
}
