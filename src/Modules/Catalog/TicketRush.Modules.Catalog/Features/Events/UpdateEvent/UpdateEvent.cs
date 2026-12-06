using System.Security.Claims;

using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Catalog.Common;
using TicketRush.Modules.Catalog.Data;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Catalog.Features.Events.UpdateEvent;

/// <summary>
/// PUT replaces these fields, all required. The venue can't change (the pricing tiers point at its sections), and
/// neither can the owner, status or market: they are simply not in this type.
/// </summary>
internal sealed record UpdateEventRequest(string Name, string? Description, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string TimeZone);

internal sealed class UpdateEventRequestValidator : AbstractValidator<UpdateEventRequest>
{
    public UpdateEventRequestValidator(TimeProvider time)
    {
        RuleFor(request => request.Name).ValidName(CatalogRules.MaxEventNameLength);
        RuleFor(request => request.Description).ValidOptionalText(CatalogRules.MaxDescriptionLength);
        this.AddScheduleRules(request => request.StartsAt, request => request.EndsAt, time);
        RuleFor(request => request.TimeZone)
            .Must(ScheduleRules.IsIanaTimeZone)
            .WithMessage("'Time Zone' must be an IANA time zone id, e.g. Europe/London.");
    }
}

/// <summary>Owner only (404 otherwise), and only with the current ETag in If-Match (428 without, 412 if stale).</summary>
internal sealed class UpdateEventHandler(OwnedEvents owned)
{
    public async Task<Result<Versioned<EventResponse>>> HandleAsync(
        Guid eventId, UpdateEventRequest request, ClaimsPrincipal user, string? ifMatch, CancellationToken cancellationToken)
    {
        Result<Event> found = await owned.FindForWriteAsync(eventId, user, ifMatch, "Catalog.UpdateEvent", cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        // Hand-written mapping, field by field: nothing from the request reaches the entity unless it is listed here.
        Event evt = found.Value;
        evt.Name = request.Name;
        evt.Description = request.Description;
        evt.StartsAt = request.StartsAt.ToUniversalTime();
        evt.EndsAt = request.EndsAt.ToUniversalTime();
        evt.TimeZone = request.TimeZone;
        owned.Touch(evt);

        Result saved = await owned.SaveAsync(cancellationToken);
        return saved.IsSuccess ? evt.ToVersionedResponse() : saved.Error;
    }
}

internal static class UpdateEventEndpoint
{
    public static IEndpointRouteBuilder MapUpdateEvent(this IEndpointRouteBuilder events)
    {
        events.MapPut("/{eventId:guid}", async Task<Results<Ok<EventResponse>, ProblemHttpResult>> (
                Guid eventId,
                UpdateEventRequest request,
                [FromHeader(Name = "If-Match")] string? ifMatch,
                UpdateEventHandler handler,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                Result<Versioned<EventResponse>> result =
                    await handler.HandleAsync(eventId, request, httpContext.User, ifMatch, cancellationToken);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                httpContext.Response.Headers.ETag = result.Value.ETag;
                return TypedResults.Ok(result.Value.Body);
            })
            .WithRequestValidation<UpdateEventRequest>()
            .RequireAuthorization(AppPolicies.Organizer)
            .WithName("UpdateEvent")
            .WithSummary("Replace your event's details. Needs If-Match with the ETag from GET: 428 without it, 412 if it is stale.");

        return events;
    }
}
