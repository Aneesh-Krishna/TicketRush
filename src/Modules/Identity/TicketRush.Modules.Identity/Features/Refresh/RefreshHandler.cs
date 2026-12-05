using System.Net;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.Refresh;

/// <summary>
/// Refresh-token rotation with reuse detection.
/// <list type="number">
/// <item>Unknown (or malformed) token: 401.</item>
/// <item>Consumed or revoked token: reuse. Somebody kept a copy of a token that was already exchanged, so either the
/// client or an attacker holds a stale one and we can't tell which. Revoke the whole family (the attacker's copy and
/// the real user's current token both die), audit it, 401.</item>
/// <item>Expired token: 401 (not reuse: nobody used it twice).</item>
/// <item>Otherwise, in one transaction: mark it consumed, point it at its replacement, insert the replacement in the
/// same family. 200 with a new access token and the new refresh token.</item>
/// </list>
/// Two requests racing with the same token both read it as unused; both UPDATE it with <c>WHERE xmin = @read</c>.
/// Postgres lets one through and makes the other wait; when the first commits, the row's xmin has changed, the
/// second UPDATE matches no row, and EF Core throws <see cref="DbUpdateConcurrencyException"/>. That loser is
/// treated as reuse (a legitimate client never sends the same token twice at once).
/// </summary>
internal sealed class RefreshHandler(
    IdentityDbContext db,
    AppUserManager users,
    SessionTokens sessions,
    AccountAudit audit,
    TimeProvider timeProvider)
{
    private const string Tag = "Identity.Refresh";

    public async Task<Result<AuthTokensResponse>> HandleAsync(RefreshRequest request, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        byte[]? hash = RefreshTokenSecret.TryHash(request.RefreshToken);
        if (hash is null)
        {
            await audit.WriteAsync(IdentityAuditActions.TokenRefresh, AuditOutcome.Failure, actor: null, target: null, ipAddress, cancellationToken);
            return AccountErrors.InvalidRefreshToken;
        }

        try
        {
            return await RotateAsync(hash, ipAddress, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Lost the race: another request consumed (or a logout/reuse revoked) this token between our read and
            // our write. Our transaction was rolled back; start clean and handle it as reuse.
            db.ChangeTracker.Clear();
            RefreshToken? token = await db.RefreshTokens.TagWith(Tag).AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.TokenHash == hash, cancellationToken);
            if (token is not null)
            {
                await sessions.RevokeFamilyAsync(token.FamilyId, cancellationToken);
            }

            await audit.WriteAsync(IdentityAuditActions.RefreshTokenReuse, AuditOutcome.Denied, actor: null, token?.UserId, ipAddress, cancellationToken);
            return AccountErrors.InvalidRefreshToken;
        }
    }

    private async Task<Result<AuthTokensResponse>> RotateAsync(byte[] hash, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        // Disposing without CommitAsync rolls back: every early return and every exception leaves nothing behind.
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        RefreshToken? current = await db.RefreshTokens.TagWith(Tag)
            .SingleOrDefaultAsync(token => token.TokenHash == hash, cancellationToken);
        if (current is null)
        {
            await audit.WriteAsync(IdentityAuditActions.TokenRefresh, AuditOutcome.Failure, actor: null, target: null, ipAddress, cancellationToken);
            return AccountErrors.InvalidRefreshToken;
        }

        if (current.ConsumedAt is not null || current.RevokedAt is not null)
        {
            await sessions.RevokeFamilyAsync(current.FamilyId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await audit.WriteAsync(IdentityAuditActions.RefreshTokenReuse, AuditOutcome.Denied, actor: null, current.UserId, ipAddress, cancellationToken);
            return AccountErrors.InvalidRefreshToken;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (current.ExpiresAt <= now)
        {
            await audit.WriteAsync(IdentityAuditActions.TokenRefresh, AuditOutcome.Failure, actor: null, current.UserId, ipAddress, cancellationToken);
            return AccountErrors.InvalidRefreshToken;
        }

        // Tokens cascade-delete with their user, so this only misses if the user was deleted mid-request.
        AppUser? user = await users.FindByIdAsync(current.UserId.ToString("D"));
        if (user is null)
        {
            await audit.WriteAsync(IdentityAuditActions.TokenRefresh, AuditOutcome.Failure, actor: null, current.UserId, ipAddress, cancellationToken);
            return AccountErrors.InvalidRefreshToken;
        }

        (RefreshToken next, string nextToken) = sessions.NewRefreshToken(current.UserId, current.FamilyId);
        current.ConsumedAt = now;
        current.ReplacedBy = next.Id;
        db.RefreshTokens.Add(next);

        // UPDATE refresh_tokens ... WHERE id = @id AND xmin = @xmin; INSERT the next one. Throws
        // DbUpdateConcurrencyException if the row changed since we read it (see the class comment).
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        AuthTokensResponse response = await sessions.ResponseAsync(user, nextToken, next.ExpiresAt);
        await audit.WriteAsync(IdentityAuditActions.TokenRefresh, AuditOutcome.Success, actor: user.Id, user.Id, ipAddress, cancellationToken);
        return response;
    }
}
