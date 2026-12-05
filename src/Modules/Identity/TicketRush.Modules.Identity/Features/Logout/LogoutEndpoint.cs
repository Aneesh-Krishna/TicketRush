using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Validation;

namespace TicketRush.Modules.Identity.Features.Logout;

internal static class LogoutEndpoint
{
    public static IEndpointRouteBuilder MapLogout(this IEndpointRouteBuilder group)
    {
        // Public: logging out must work after the access token has expired. The refresh token is the proof, and
        // all it can do here is end its own session.
        group.MapPost("/logout", async Task<NoContent> (
                LogoutRequest request, LogoutHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                await handler.HandleAsync(request, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithRequestValidation<LogoutRequest>()
            .AllowAnonymous()
            .WithName("Logout")
            .WithSummary("End the session this refresh token belongs to. Always 204.");

        return group;
    }
}
