using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.Login;

internal static class LoginEndpoint
{
    public static IEndpointRouteBuilder MapLogin(this IEndpointRouteBuilder group)
    {
        // Public: this is where a caller proves who they are, so it can't require that already.
        group.MapPost("/login", async Task<Results<Ok<AuthTokensResponse>, Ok<CookieSessionResponse>, ProblemHttpResult, ValidationProblem>> (
                LoginRequest request,
                [FromQuery(Name = TokenDelivery.QueryName)] TokenDelivery? mode,
                LoginHandler handler,
                TokenCookies cookies,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                Result<AuthTokensResponse> result = await handler.HandleAsync(request, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return TokenDeliveryResults.Deliver(result, mode ?? TokenDelivery.Body, cookies, httpContext.Response);
            })
            .WithRequestValidation<LoginRequest>()
            .AllowAnonymous()
            .WithName("Login")
            .WithSummary("Sign in with an email and password. ?mode=cookie sets HttpOnly cookies instead of returning the tokens. Every failure is the same 401.");

        return group;
    }
}
