using System.Net;
using System.Security.Claims;

using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Contracts;
using TicketRush.Modules.Identity.Data;

namespace TicketRush.Modules.Identity.Features.SetPassword;

internal sealed record SetPasswordRequest(string NewPassword);

internal sealed class SetPasswordRequestValidator : AbstractValidator<SetPasswordRequest>
{
    public SetPasswordRequestValidator() => RuleFor(request => request.NewPassword).ValidPasswordInput();
}

internal static class SetPasswordEndpoint
{
    public static IEndpointRouteBuilder MapSetPassword(this IEndpointRouteBuilder group)
    {
        // Signed in: the user id comes from the access token, so a caller can only set their own password.
        group.MapPost("/password", async Task<Results<NoContent, ProblemHttpResult>> (
                SetPasswordRequest request, SetPasswordHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                if (!Guid.TryParse(httpContext.User.FindFirstValue(AppClaims.Subject), out Guid userId))
                {
                    return AccountErrors.UnknownUser.ToProblem();
                }

                Result result = await handler.HandleAsync(userId, request, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
            })
            .WithRequestValidation<SetPasswordRequest>()
            .RequireAuthorization()
            .WithName("SetPassword")
            .WithSummary("Add a password to an account that has none (created through Google). 409 if it already has one.");

        return group;
    }
}

/// <summary>
/// Adds a first password. Only for accounts without one: replacing an existing password must prove the current one
/// (change-password), or a stolen access token would be enough to take the account over for good.
/// </summary>
internal sealed class SetPasswordHandler(AppUserManager users, AccountAudit audit)
{
    public async Task<Result> HandleAsync(Guid userId, SetPasswordRequest request, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        AppUser? user = await users.FindByIdAsync(userId.ToString("D"));
        if (user is null)
        {
            return AccountErrors.UnknownUser;
        }

        // AddPasswordAsync checks this too (UserAlreadyHasPassword); asking first keeps the answer the same 409.
        if (await users.HasPasswordAsync(user))
        {
            await audit.WriteAsync(IdentityAuditActions.PasswordSet, AuditOutcome.Failure, actor: user.Id, user.Id, ipAddress, cancellationToken);
            return AccountErrors.PasswordAlreadySet;
        }

        IdentityResult result = await users.AddPasswordAsync(user, request.NewPassword);
        if (!result.Succeeded)
        {
            await audit.WriteAsync(IdentityAuditActions.PasswordSet, AuditOutcome.Failure, actor: user.Id, user.Id, ipAddress, cancellationToken);

            // ConcurrencyFailure: a parallel request changed the account first (most likely it set a password).
            return result.Errors.Any(error => error.Code is nameof(IdentityErrorDescriber.UserAlreadyHasPassword) or nameof(IdentityErrorDescriber.ConcurrencyFailure))
                ? AccountErrors.PasswordAlreadySet
                : AccountErrors.WeakPassword(result);
        }

        await audit.WriteAsync(IdentityAuditActions.PasswordSet, AuditOutcome.Success, actor: user.Id, user.Id, ipAddress, cancellationToken);
        return Result.Success();
    }
}
