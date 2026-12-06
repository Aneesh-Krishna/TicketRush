using System.Net;

using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.External;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.ExternalExchange;

internal sealed record ExternalExchangeRequest(string Code);

internal sealed class ExternalExchangeRequestValidator : AbstractValidator<ExternalExchangeRequest>
{
    public ExternalExchangeRequestValidator() =>
        RuleFor(request => request.Code).NotEmpty().MaximumLength(ExternalLoginCodes.MaxCodeLength);
}

internal static class ExternalExchangeEndpoint
{
    public static IEndpointRouteBuilder MapExternalExchange(this IEndpointRouteBuilder group)
    {
        // Public: the one-time code from the Google callback is the proof of who the caller is.
        group.MapPost("/external/exchange", async Task<Results<Ok<AuthTokensResponse>, Ok<CookieSessionResponse>, ProblemHttpResult, ValidationProblem>> (
                ExternalExchangeRequest request,
                [FromQuery(Name = TokenDelivery.QueryName)] TokenDelivery? mode,
                ExternalExchangeHandler handler,
                TokenCookies cookies,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                Result<AuthTokensResponse> result = await handler.HandleAsync(request, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return TokenDeliveryResults.Deliver(result, mode ?? TokenDelivery.Body, cookies, httpContext.Response);
            })
            .WithRequestValidation<ExternalExchangeRequest>()
            .AllowAnonymous()
            .WithName("ExternalExchange")
            .WithSummary("Trade the one-time code from a Google sign-in for tokens (?mode=cookie too). The code works once, for 60 seconds.");

        return group;
    }
}

/// <summary>Redeems a one-time code and starts a session, exactly like a password login.</summary>
internal sealed class ExternalExchangeHandler(ExternalLoginCodes codes, AppUserManager users, SessionTokens sessions, AccountAudit audit)
{
    public async Task<Result<AuthTokensResponse>> HandleAsync(ExternalExchangeRequest request, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        Guid? userId = await codes.RedeemAsync(request.Code, cancellationToken);
        AppUser? user = userId is { } id ? await users.FindByIdAsync(id.ToString("D")) : null;
        if (user is null)
        {
            await audit.WriteAsync(IdentityAuditActions.ExternalCodeExchange, AuditOutcome.Failure, actor: null, userId, ipAddress, cancellationToken);
            return AccountErrors.InvalidExchangeCode;
        }

        // Locked within the 60 seconds since the code was issued: still no way in.
        if (await users.IsLockedOutAsync(user))
        {
            await audit.WriteAsync(IdentityAuditActions.ExternalCodeExchange, AuditOutcome.Denied, actor: null, user.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidExchangeCode;
        }

        AuthTokensResponse tokens = await sessions.StartSessionAsync(user, cancellationToken);
        await audit.WriteAsync(IdentityAuditActions.ExternalCodeExchange, AuditOutcome.Success, actor: user.Id, user.Id, ipAddress, cancellationToken);
        return tokens;
    }
}
