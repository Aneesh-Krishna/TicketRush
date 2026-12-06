using System.Security.Claims;

using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using TicketRush.BuildingBlocks.Markets;
using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Catalog.Authorization;
using TicketRush.Modules.Catalog.Common;
using TicketRush.Modules.Catalog.Data;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Catalog.Features.Events.CreateEvent;

/// <summary>
/// What an organizer may set. Not here, so not settable: the id, the owner (always the caller), the status (always
/// Draft; publishing is its own endpoint), the market (the request's). Extra JSON properties are ignored.
/// </summary>
/// <param name="TimeZone">IANA id. Optional: defaults to the market's time zone.</param>
internal sealed record CreateEventRequest(
    Guid VenueId, string Name, string? Description, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string? TimeZone);

internal sealed class CreateEventRequestValidator : AbstractValidator<CreateEventRequest>
{
    public CreateEventRequestValidator(TimeProvider time)
    {
        RuleFor(request => request.VenueId).NotEmpty();
        RuleFor(request => request.Name).ValidName(CatalogRules.MaxEventNameLength);
        RuleFor(request => request.Description).ValidOptionalText(CatalogRules.MaxDescriptionLength);
        this.AddScheduleRules(request => request.StartsAt, request => request.EndsAt, time);
        RuleFor(request => request.TimeZone)
            .Must(ScheduleRules.IsIanaTimeZone)
            .When(request => request.TimeZone is not null)
            .WithMessage("'Time Zone' must be an IANA time zone id, e.g. Europe/London.");
    }
}

internal sealed class CreateEventHandler(
    CatalogDbContext db, TimeProvider time, IMarketContext market, IOptionsMonitor<MarketOptions> markets)
{
    public async Task<Result<Versioned<EventResponse>>> HandleAsync(
        Guid organizerId, CreateEventRequest request, CancellationToken cancellationToken)
    {
        // The query filter limits this to the request's market: another market's venue is "unavailable" too.
        bool venueIsPublished = await db.Venues
            .TagWith("Catalog.CreateEvent.Venue")
            .AnyAsync(venue => venue.Id == request.VenueId && venue.Status == PublicationStatus.Published, cancellationToken);

        if (!venueIsPublished)
        {
            return CatalogErrors.VenueUnavailable;
        }

        DateTimeOffset now = time.GetUtcNow();
        Event evt = new()
        {
            Id = Guid.CreateVersion7(now),
            OrganizerId = organizerId,
            VenueId = request.VenueId,
            Name = request.Name,
            Description = request.Description,
            StartsAt = request.StartsAt.ToUniversalTime(),
            EndsAt = request.EndsAt.ToUniversalTime(),
            TimeZone = request.TimeZone ?? markets.Get(market.Current).TimeZone,
            Status = PublicationStatus.Draft,
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.Events.Add(evt);
        await db.SaveChangesAsync(cancellationToken);
        return evt.ToVersionedResponse();
    }
}

internal static class CreateEventEndpoint
{
    public static IEndpointRouteBuilder MapCreateEvent(this IEndpointRouteBuilder events)
    {
        events.MapPost("/", async Task<Results<Created<EventResponse>, ProblemHttpResult>> (
                CreateEventRequest request, CreateEventHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                // The owner is whoever the token says is calling, never a value from the body.
                if (!httpContext.User.TryGetUserId(out Guid organizerId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                Result<Versioned<EventResponse>> result = await handler.HandleAsync(organizerId, request, cancellationToken);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                httpContext.Response.Headers.ETag = result.Value.ETag;
                return TypedResults.Created(HttpLocations.ChildOf(httpContext.Request, result.Value.Body.Id), result.Value.Body);
            })
            .WithRequestValidation<CreateEventRequest>()
            .RequireAuthorization(AppPolicies.Organizer)
            .WithName("CreateEvent")
            .WithSummary("Create a draft event at a published venue (organizers). You become its owner.");

        return events;
    }
}
