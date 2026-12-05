using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace TicketRush.Modules.Identity.Features.Antiforgery;

internal static class AntiforgeryEndpoint
{
    public static IEndpointRouteBuilder MapAntiforgery(this IEndpointRouteBuilder group)
    {
        // Signed in: the token is bound to the user (its sub claim), so it must be fetched after login. A cookie-mode
        // client calls this once after signing in and sends the token in the header on every POST/PUT/PATCH/DELETE.
        // GET, so it needs no antiforgery token itself; another site can trigger it but can't read the response (CORS).
        group.MapGet("/antiforgery", Results<Ok<AntiforgeryTokenResponse>, ProblemHttpResult> (
                IAntiforgery antiforgery, IOptions<AntiforgeryOptions> options, HttpContext httpContext) =>
            {
                // The antiforgery cookie is Secure-only; IAntiforgery throws (a 500) if asked to set it over HTTP.
                if (!httpContext.Request.IsHttps)
                {
                    return TypedResults.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "HTTPS required.",
                        detail: "Antiforgery tokens are only issued over HTTPS.");
                }

                // Sets the HttpOnly antiforgery cookie and returns the matching request token.
                AntiforgeryTokenSet tokens = antiforgery.GetAndStoreTokens(httpContext);
                return TypedResults.Ok(new AntiforgeryTokenResponse(tokens.RequestToken!, options.Value.HeaderName!));
            })
            .RequireAuthorization()
            .WithName("GetAntiforgeryToken")
            .WithSummary("Get an antiforgery token for cookie mode. Send it in the named header on every state-changing request.");

        return group;
    }
}

internal sealed record AntiforgeryTokenResponse(string RequestToken, string HeaderName);
