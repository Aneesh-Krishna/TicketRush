using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

using TicketRush.BuildingBlocks.Http;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Catalog.Common;
using TicketRush.Modules.Catalog.Data;

namespace TicketRush.Modules.Catalog.Features.Events.ListEvents;

internal sealed record EventSummaryResponse(
    Guid Id, string Name, Guid VenueId, string VenueName, string City, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string TimeZone);

/// <summary>
/// The public event list: this market's published events that haven't ended, soonest first. Drafts never appear,
/// whoever asks (an organizer sees their drafts one by one, through GET /events/{id}).
/// </summary>
internal sealed class ListEventsHandler(CatalogDbContext db, TimeProvider time)
{
    public async Task<PagedResponse<EventSummaryResponse>> HandleAsync(PageQuery query, CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        IQueryable<Event> listed = db.Events
            .TagWith("Catalog.ListEvents")
            .Where(evt => evt.Status == PublicationStatus.Published && evt.EndsAt > now);

        int total = await listed.CountAsync(cancellationToken);
        List<EventSummaryResponse> items = await listed
            .OrderBy(evt => evt.StartsAt)
            .ThenBy(evt => evt.Id) // unique tie-breaker: stable pages
            .Skip(query.Skip)
            .Take(query.PageSizeOrDefault)
            .Select(evt => new EventSummaryResponse(
                evt.Id, evt.Name, evt.VenueId, evt.Venue!.Name, evt.Venue.City, evt.StartsAt, evt.EndsAt, evt.TimeZone))
            .ToListAsync(cancellationToken);

        return new PagedResponse<EventSummaryResponse>(items, query.PageOrDefault, query.PageSizeOrDefault, total);
    }
}

internal static class ListEventsEndpoint
{
    public static IEndpointRouteBuilder MapListEvents(this IEndpointRouteBuilder events)
    {
        // Public: the storefront. Anyone browses events before (or without) signing up. Read-only, published events
        // only, at most 100 a page, and rate limited per IP because it costs a query and needs no account.
        events.MapGet("/", async Task<Ok<PagedResponse<EventSummaryResponse>>> (
                [AsParameters] PageQuery query, ListEventsHandler handler, CancellationToken cancellationToken) =>
                TypedResults.Ok(await handler.HandleAsync(query, cancellationToken)))
            .WithRequestValidation<PageQuery>()
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Public)
            .WithName("ListEvents")
            .WithSummary("Published, upcoming events in this market, soonest first. ?page (from 1) and ?pageSize (1-100, default 20).");

        return events;
    }
}
