using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Catalog.Data;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Catalog.Features.Venues.PublishVenue;

/// <summary>Makes a draft venue public. From then on organizers can put events there. One way: no unpublish.</summary>
internal sealed class PublishVenueHandler(CatalogDbContext db, TimeProvider time)
{
    public async Task<Result<VenueResponse>> HandleAsync(Guid venueId, CancellationToken cancellationToken)
    {
        Venue? venue = await db.Venues
            .TagWith("Catalog.PublishVenue")
            .Include(v => v.SeatMap)
            .SingleOrDefaultAsync(v => v.Id == venueId, cancellationToken);

        if (venue is null)
        {
            return CatalogErrors.VenueNotFound;
        }

        if (venue.Status == PublicationStatus.Published)
        {
            return CatalogErrors.VenueAlreadyPublished;
        }

        venue.Status = PublicationStatus.Published;
        venue.PublishedAt = time.GetUtcNow();

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another admin published it between our read and our write (xmin moved).
            return CatalogErrors.VenueAlreadyPublished;
        }

        return venue.ToResponse();
    }
}

internal static class PublishVenueEndpoint
{
    public static IEndpointRouteBuilder MapPublishVenue(this IEndpointRouteBuilder venues)
    {
        venues.MapPost("/{venueId:guid}/publish", async Task<Results<Ok<VenueResponse>, ProblemHttpResult>> (
                Guid venueId, PublishVenueHandler handler, CancellationToken cancellationToken) =>
            {
                Result<VenueResponse> result = await handler.HandleAsync(venueId, cancellationToken);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
            })
            .RequireAuthorization(AppPolicies.Admin)
            .WithName("PublishVenue")
            .WithSummary("Publish a draft venue (admins). 409 if it is already published.");

        return venues;
    }
}
