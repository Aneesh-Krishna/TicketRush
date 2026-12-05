using System.Net;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.Login;

/// <summary>
/// Checks an email and password. Every failure returns the same <see cref="AccountErrors.InvalidCredentials"/>,
/// and every attempt is audited. Lockout: 5 wrong passwords in a row lock the account for 15 minutes (IdentityModule).
/// Success starts a new session: a 10-minute access token and the first refresh token of a new family.
/// </summary>
internal sealed class LoginHandler(AppUserManager users, PasswordTimingEqualizer timing, AccountAudit audit, SessionTokens sessions)
{
    public async Task<Result<AuthTokensResponse>> HandleAsync(LoginRequest request, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        AppUser? user = await users.FindByEmailAsync(request.Email);
        if (user is null)
        {
            timing.VerifyAgainstDummy(request.Password);
            await audit.WriteAsync(IdentityAuditActions.Login, AuditOutcome.Failure, actor: null, target: null, ipAddress, cancellationToken);
            return AccountErrors.InvalidCredentials;
        }

        // Locked: refuse without checking the password, so guesses made during the lockout teach the attacker
        // nothing. Hash anyway, so a locked account answers as slowly as any other.
        if (await users.IsLockedOutAsync(user))
        {
            timing.VerifyAgainstDummy(request.Password);
            await audit.WriteAsync(IdentityAuditActions.Login, AuditOutcome.Denied, actor: null, user.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidCredentials;
        }

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user);
            if (await users.IsLockedOutAsync(user))
            {
                // This failure was the one that locked the account.
                await audit.WriteAsync(IdentityAuditActions.Lockout, AuditOutcome.Denied, actor: null, user.Id, ipAddress, cancellationToken);
            }

            await audit.WriteAsync(IdentityAuditActions.Login, AuditOutcome.Failure, actor: null, user.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidCredentials;
        }

        // Checked after the password, so only someone who knows it gets this far; still the same 401.
        if (!await users.IsEmailConfirmedAsync(user))
        {
            await audit.WriteAsync(IdentityAuditActions.Login, AuditOutcome.Denied, actor: null, user.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidCredentials;
        }

        // "5 in a row": a successful login starts the count again.
        await users.ResetAccessFailedCountAsync(user);
        AuthTokensResponse tokens = await sessions.StartSessionAsync(user, cancellationToken);
        await audit.WriteAsync(IdentityAuditActions.Login, AuditOutcome.Success, actor: user.Id, user.Id, ipAddress, cancellationToken);
        return tokens;
    }
}
