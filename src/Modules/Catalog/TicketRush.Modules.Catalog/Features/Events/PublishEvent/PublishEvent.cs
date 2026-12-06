using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Catalog.Data;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Catalog.Features.Events.PublishEvent;

/// <summary>
/// Makes a draft public. It must have at least one pricing tier (something to sell) and must not have started.
/// One way: there is no unpublish. Pricing is frozen from here on (Phase 2 sells against it).
/// </summary>
internal sealed class PublishEventHandler(OwnedEvents owned, TimeProvider time)
{
    public async Task<Result<Versioned<EventResponse>>> HandleAsync(
        Guid eventId, ClaimsPrincipal user, string? ifMatch, CancellationToken cancellationToken)
    {
        Result<Event> found = await owned.FindForWriteAsync(eventId, user, ifMatch, "Catalog.PublishEvent", cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Event evt = found.Value;
        DateTimeOffset now = time.GetUtcNow();

        if (evt.Status == PublicationStatus.Published)
        {
            return CatalogErrors.EventAlreadyPublished;
        }

        if (evt.Tiers.Count == 0)
        {
            return CatalogErrors.EventHasNoTiers;
        }

        if (evt.StartsAt <= now)
        {
            return CatalogErrors.EventInPast;
        }

        evt.Status = PublicationStatus.Published;
        evt.PublishedAt = now;
        owned.Touch(evt);

        Result saved = await owned.SaveAsync(cancellationToken);
        return saved.IsSuccess ? evt.ToVersionedResponse() : saved.Error;
    }
}

internal static class PublishEventEndpoint
{
    public static IEndpointRouteBuilder MapPublishEvent(this IEndpointRouteBuilder events)
    {
        events.MapPost("/{eventId:guid}/publish", async Task<Results<Ok<EventResponse>, ProblemHttpResult>> (
                Guid eventId,
                [FromHeader(Name = "If-Match")] string? ifMatch,
                PublishEventHandler handler,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                Result<Versioned<EventResponse>> result = await handler.HandleAsync(eventId, httpContext.User, ifMatch, cancellationToken);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                httpContext.Response.Headers.ETag = result.Value.ETag;
                return TypedResults.Ok(result.Value.Body);
            })
            .RequireAuthorization(AppPolicies.Organizer)
            .WithName("PublishEvent")
            .WithSummary("Publish your draft event. Needs If-Match and at least one pricing tier.");

        return events;
    }
}
