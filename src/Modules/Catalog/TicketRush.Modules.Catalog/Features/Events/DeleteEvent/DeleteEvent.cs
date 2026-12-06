using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Catalog.Data;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Catalog.Features.Events.DeleteEvent;

/// <summary>
/// Deletes a draft event and its tiers. Published events stay (409): people may already hold tickets for them.
/// Same guards as an update: owner only (404), current If-Match (428/412).
/// </summary>
internal sealed class DeleteEventHandler(CatalogDbContext db, OwnedEvents owned)
{
    public async Task<Result> HandleAsync(Guid eventId, ClaimsPrincipal user, string? ifMatch, CancellationToken cancellationToken)
    {
        Result<Event> found = await owned.FindForWriteAsync(eventId, user, ifMatch, "Catalog.DeleteEvent", cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (found.Value.Status == PublicationStatus.Published)
        {
            return CatalogErrors.EventPublished;
        }

        // The DELETE also carries "AND xmin = @version": an edit that lands first makes this a 412, not a silent loss.
        db.Events.Remove(found.Value);
        return await owned.SaveAsync(cancellationToken);
    }
}

internal static class DeleteEventEndpoint
{
    public static IEndpointRouteBuilder MapDeleteEvent(this IEndpointRouteBuilder events)
    {
        events.MapDelete("/{eventId:guid}", async Task<Results<NoContent, ProblemHttpResult>> (
                Guid eventId,
                [FromHeader(Name = "If-Match")] string? ifMatch,
                DeleteEventHandler handler,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                Result result = await handler.HandleAsync(eventId, httpContext.User, ifMatch, cancellationToken);
                return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
            })
            .RequireAuthorization(AppPolicies.Organizer)
            .WithName("DeleteEvent")
            .WithSummary("Delete your draft event. Needs If-Match. 409 if it is published.");

        return events;
    }
}
