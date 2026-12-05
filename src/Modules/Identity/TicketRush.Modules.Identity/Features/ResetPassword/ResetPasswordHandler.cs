using System.Net;

using Microsoft.AspNetCore.Identity;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.ResetPassword;

/// <summary>
/// Sets a new password with a reset token. Identity checks the token first, then the password rules, then saves the
/// new hash with a new security stamp, which makes this token (and any other outstanding one) unusable: single use.
/// A weak password fails before anything is saved, so the token still works for a second try.
/// A successful reset also revokes every refresh-token family the user has: a session opened with the old
/// (possibly stolen) password dies with it.
/// </summary>
internal sealed class ResetPasswordHandler(AppUserManager users, AccountAudit audit, SessionTokens sessions)
{
    public async Task<Result> HandleAsync(ResetPasswordRequest request, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        AppUser? user = await users.FindByIdAsync(request.UserId.ToString("D"));
        string? token = TokenEncoding.TryDecode(request.Token);
        if (user is null || token is null)
        {
            await audit.WriteAsync(IdentityAuditActions.PasswordReset, AuditOutcome.Failure, actor: null, user?.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidToken;
        }

        IdentityResult result = await users.ResetPasswordAsync(user, token, request.NewPassword);
        if (!result.Succeeded)
        {
            await audit.WriteAsync(IdentityAuditActions.PasswordReset, AuditOutcome.Failure, actor: null, user.Id, ipAddress, cancellationToken);
            return result.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.InvalidToken))
                ? AccountErrors.InvalidToken
                : AccountErrors.WeakPassword(result);
        }

        await sessions.RevokeAllAsync(user.Id, cancellationToken);
        await audit.WriteAsync(IdentityAuditActions.PasswordReset, AuditOutcome.Success, actor: user.Id, user.Id, ipAddress, cancellationToken);
        return Result.Success();
    }
}
