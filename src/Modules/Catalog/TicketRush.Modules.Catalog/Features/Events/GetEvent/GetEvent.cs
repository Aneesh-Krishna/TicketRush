using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

using TicketRush.BuildingBlocks.Http;
using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Catalog.Data;

namespace TicketRush.Modules.Catalog.Features.Events.GetEvent;

/// <summary>
/// One event with its pricing. Published: anyone. Draft: its owner only; for everyone else (anonymous, customers,
/// other organizers) it is a 404 identical to a missing id, so drafts can't be discovered by guessing ids.
/// </summary>
internal sealed class GetEventHandler(CatalogDbContext db, OwnedEvents owned)
{
    public async Task<Result<Versioned<EventResponse>>> HandleAsync(Guid eventId, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        Event? evt = await db.Events
            .TagWith("Catalog.GetEvent")
            .AsNoTracking()
            .Include(e => e.Tiers)
            .SingleOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        if (evt is null || (evt.Status != PublicationStatus.Published && !await owned.IsOwnerAsync(user, evt)))
        {
            return CatalogErrors.EventNotFound;
        }

        return evt.ToVersionedResponse();
    }
}

internal static class GetEventEndpoint
{
    public static IEndpointRouteBuilder MapGetEvent(this IEndpointRouteBuilder events)
    {
        // Public: published event pages are what buyers browse before signing up. A signed-in owner also sees their
        // drafts here (the handler checks ownership for drafts). Rate limited per IP.
        events.MapGet("/{eventId:guid}", async Task<Results<Ok<EventResponse>, ProblemHttpResult>> (
                Guid eventId, GetEventHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                Result<Versioned<EventResponse>> result = await handler.HandleAsync(eventId, httpContext.User, cancellationToken);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                httpContext.Response.Headers.ETag = result.Value.ETag;
                return TypedResults.Ok(result.Value.Body);
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Public)
            .WithName("GetEvent")
            .WithSummary("An event and its pricing tiers, with its ETag. Drafts: owner only (404 for anyone else).");

        return events;
    }
}
