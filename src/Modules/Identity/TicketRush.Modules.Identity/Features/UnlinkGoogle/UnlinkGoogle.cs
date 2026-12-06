using System.Net;
using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Contracts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.External;

namespace TicketRush.Modules.Identity.Features.UnlinkGoogle;

internal static class UnlinkGoogleEndpoint
{
    public static IEndpointRouteBuilder MapUnlinkGoogle(this IEndpointRouteBuilder group)
    {
        // Signed in: the user id comes from the access token, so a caller can only unlink their own Google account.
        group.MapDelete("/logins/google", async Task<Results<NoContent, ProblemHttpResult>> (
                UnlinkGoogleHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                if (!Guid.TryParse(httpContext.User.FindFirstValue(AppClaims.Subject), out Guid userId))
                {
                    return AccountErrors.UnknownUser.ToProblem();
                }

                Result result = await handler.HandleAsync(userId, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
            })
            .RequireAuthorization()
            .WithName("UnlinkGoogle")
            .WithSummary("Remove your linked Google account. 409 if it is your only way to sign in (set a password first).");

        return group;
    }
}

/// <summary>
/// Removes the user's Google login, unless it is their last way to sign in. Sign-in methods are the password and
/// each external login. (Email OTP is not counted: it is a fallback that depends on the mailbox, not a credential
/// the user chose to keep.) Without this guard the account would be stranded: no password, no Google.
/// </summary>
internal sealed class UnlinkGoogleHandler(AppUserManager users, AccountAudit audit)
{
    public async Task<Result> HandleAsync(Guid userId, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        AppUser? user = await users.FindByIdAsync(userId.ToString("D"));
        if (user is null)
        {
            return AccountErrors.UnknownUser;
        }

        IList<UserLoginInfo> logins = await users.GetLoginsAsync(user);
        UserLoginInfo? google = logins.FirstOrDefault(login => login.LoginProvider == ExternalAuth.GoogleScheme);
        if (google is null)
        {
            return AccountErrors.ExternalLoginNotFound;
        }

        int otherMethods = logins.Count - 1 + (await users.HasPasswordAsync(user) ? 1 : 0);
        if (otherMethods == 0)
        {
            await audit.WriteAsync(IdentityAuditActions.ExternalLoginUnlinked, AuditOutcome.Denied, actor: user.Id, user.Id, ipAddress, cancellationToken);
            return AccountErrors.LastSignInMethod;
        }

        // RemoveLoginAsync also renews the security stamp. A failure here (a concurrency conflict) is a 500.
        IdentityResult removed = await users.RemoveLoginAsync(user, google.LoginProvider, google.ProviderKey);
        if (!removed.Succeeded)
        {
            throw new InvalidOperationException(
                $"Unlinking Google failed unexpectedly: {string.Join(", ", removed.Errors.Select(error => error.Code))}");
        }

        await audit.WriteAsync(IdentityAuditActions.ExternalLoginUnlinked, AuditOutcome.Success, actor: user.Id, user.Id, ipAddress, cancellationToken);
        return Result.Success();
    }
}
