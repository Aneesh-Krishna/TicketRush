using System.Net;

using Microsoft.EntityFrameworkCore;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.Logout;

/// <summary>
/// Revokes the refresh token's whole family, so neither it nor any token rotated from it works again. The access
/// token in the client's hands stays valid until it expires (at most 10 minutes): JWTs can't be recalled, which is
/// why they are short-lived. Always succeeds, even for an unknown token: logout is idempotent and isn't an oracle.
/// </summary>
internal sealed class LogoutHandler(IdentityDbContext db, SessionTokens sessions, AccountAudit audit)
{
    public async Task HandleAsync(LogoutRequest request, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        if (RefreshTokenSecret.TryHash(request.RefreshToken) is not { } hash)
        {
            return;
        }

        RefreshToken? token = await db.RefreshTokens.TagWith("Identity.Logout").AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.TokenHash == hash, cancellationToken);
        if (token is null)
        {
            return;
        }

        await sessions.RevokeFamilyAsync(token.FamilyId, cancellationToken);
        await audit.WriteAsync(IdentityAuditActions.Logout, AuditOutcome.Success, actor: token.UserId, token.UserId, ipAddress, cancellationToken);
    }
}
