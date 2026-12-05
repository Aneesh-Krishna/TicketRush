using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;

namespace TicketRush.Modules.Identity.Features.Login;

internal static class LoginEndpoint
{
    public static IEndpointRouteBuilder MapLogin(this IEndpointRouteBuilder group)
    {
        // Public: this is where a caller proves who they are, so it can't require that already.
        group.MapPost("/login", async Task<Results<NoContent, ProblemHttpResult>> (
                LoginRequest request, LoginHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                Result result = await handler.HandleAsync(request, httpContext.Connection.RemoteIpAddress, cancellationToken);

                // Step 8: 200 with the access token and refresh token.
                return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
            })
            .WithRequestValidation<LoginRequest>()
            .AllowAnonymous()
            .WithName("Login")
            .WithSummary("Check an email and password. Every failure is the same 401.");

        return group;
    }
}
