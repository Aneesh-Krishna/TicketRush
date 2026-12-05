using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.VerifyOtp;

internal static class VerifyOtpEndpoint
{
    public static IEndpointRouteBuilder MapVerifyOtp(this IEndpointRouteBuilder group)
    {
        // Public: like login, this is where a caller proves who they are (the emailed code is the proof).
        group.MapPost("/otp/verify", async Task<Results<Ok<AuthTokensResponse>, Ok<CookieSessionResponse>, ProblemHttpResult, ValidationProblem>> (
                VerifyOtpRequest request,
                [FromQuery(Name = TokenDelivery.QueryName)] TokenDelivery? mode,
                VerifyOtpHandler handler,
                TokenCookies cookies,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                Result<AuthTokensResponse> result = await handler.HandleAsync(request, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return TokenDeliveryResults.Deliver(result, mode ?? TokenDelivery.Body, cookies, httpContext.Response);
            })
            .WithRequestValidation<VerifyOtpRequest>()
            .AllowAnonymous()
            .WithName("VerifyOtp")
            .WithSummary("Sign in with an emailed code. Same response as login (?mode=cookie too). Every failure is the same 401.");

        return group;
    }
}
