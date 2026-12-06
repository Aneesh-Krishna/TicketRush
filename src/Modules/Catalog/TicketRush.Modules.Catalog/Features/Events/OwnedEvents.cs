using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

using Npgsql;

using TicketRush.BuildingBlocks.Http;
using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Catalog.Authorization;
using TicketRush.Modules.Catalog.Data;

namespace TicketRush.Modules.Catalog.Features.Events;

/// <summary>
/// The one way the write slices get an event: load it, then ask the authorization service whether the caller owns
/// it, then check If-Match. The order is the point:
/// <list type="number">
/// <item>Missing (or in another market, thanks to the query filter) and not yours give the same 404. A 403 for "not
/// yours" would confirm the id exists: with ids from a public list, a stranger could then probe for drafts
/// (OWASP API1, BOLA).</item>
/// <item>The ETag is checked only after ownership, for the same reason: a 412 or 428 would also confirm existence.</item>
/// </list>
/// </summary>
internal sealed class OwnedEvents(CatalogDbContext db, IAuthorizationService authorization, TimeProvider time)
{
    /// <summary>The event, tracked and with its tiers, if it exists here, the caller owns it, and If-Match is current.</summary>
    public async Task<Result<Event>> FindForWriteAsync(
        Guid eventId, ClaimsPrincipal user, string? ifMatch, string queryTag, CancellationToken cancellationToken)
    {
        Event? evt = await db.Events
            .TagWith(queryTag)
            .Include(e => e.Tiers)
            .SingleOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        if (evt is null || !await IsOwnerAsync(user, evt))
        {
            return CatalogErrors.EventNotFound;
        }

        return ETags.CheckIfMatch(ifMatch, evt.Version) is { } precondition ? precondition : evt;
    }

    public async Task<bool> IsOwnerAsync(ClaimsPrincipal user, Event evt) =>
        (await authorization.AuthorizeAsync(user, evt, OwnerRequirement.Instance)).Succeeded;

    /// <summary>
    /// Marks the event row as changed, even if only its tiers changed: the UPDATE carries "AND xmin = @version", so a
    /// concurrent writer of the same event (or any of its tiers) loses with 412, and the event gets a new ETag.
    /// IsModified is forced because the fake clock in tests (or two writes in one tick) may give the same timestamp,
    /// and EF Core skips an UPDATE whose values didn't change.
    /// </summary>
    public void Touch(Event evt)
    {
        evt.UpdatedAt = time.GetUtcNow();
        db.Entry(evt).Property(e => e.UpdatedAt).IsModified = true;
    }

    /// <summary>
    /// SaveChanges, with a lost race turned into 412: someone wrote the event between our read and our write (the
    /// ETag check passed, but the row's xmin no longer matched in the UPDATE/DELETE).
    /// </summary>
    /// <param name="onUniqueViolation">The answer when a unique index refuses the write (a duplicate that a
    /// concurrent request inserted after our own check). Null: the exception propagates (a bug, so a 500).</param>
    public async Task<Result> SaveAsync(CancellationToken cancellationToken, Error? onUniqueViolation = null)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return ETags.VersionMismatch;
        }
        catch (DbUpdateException exception) when (
            onUniqueViolation is not null && exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return onUniqueViolation;
        }
    }
}
