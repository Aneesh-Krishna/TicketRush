using System.Net;

using Microsoft.AspNetCore.Identity;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.ChangePassword;

/// <summary>
/// Changes the signed-in user's password. Identity checks the current password, then the new one's rules, then saves
/// the new hash with a <b>new security stamp</b> (which also voids every outstanding reset/confirmation link).
/// Then every refresh-token family is revoked: if the password changed because it leaked, whoever used it is signed
/// out everywhere. Their access tokens die within 10 minutes. The client signs in again with the new password.
/// </summary>
internal sealed class ChangePasswordHandler(AppUserManager users, SessionTokens sessions, AccountAudit audit)
{
    public async Task<Result> HandleAsync(Guid userId, ChangePasswordRequest request, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        AppUser? user = await users.FindByIdAsync(userId.ToString("D"));
        if (user is null)
        {
            return AccountErrors.UnknownUser;
        }

        IdentityResult result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            await audit.WriteAsync(IdentityAuditActions.PasswordChange, AuditOutcome.Failure, actor: user.Id, user.Id, ipAddress, cancellationToken);
            return result.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.PasswordMismatch))
                ? AccountErrors.InvalidCurrentPassword
                : AccountErrors.WeakPassword(result);
        }

        await sessions.RevokeAllAsync(user.Id, cancellationToken);
        await audit.WriteAsync(IdentityAuditActions.PasswordChange, AuditOutcome.Success, actor: user.Id, user.Id, ipAddress, cancellationToken);
        return Result.Success();
    }
}
