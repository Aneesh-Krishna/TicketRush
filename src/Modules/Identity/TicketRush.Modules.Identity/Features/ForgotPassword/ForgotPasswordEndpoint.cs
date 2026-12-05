using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Validation;

namespace TicketRush.Modules.Identity.Features.ForgotPassword;

internal static class ForgotPasswordEndpoint
{
    public static IEndpointRouteBuilder MapForgotPassword(this IEndpointRouteBuilder group)
    {
        // Public: for users who can't sign in. Always 202, so it can't be used to test which emails have accounts.
        group.MapPost("/forgot-password", async Task<Accepted> (
                ForgotPasswordRequest request, ForgotPasswordHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                await handler.HandleAsync(request, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return TypedResults.Accepted((string?)null);
            })
            .WithRequestValidation<ForgotPasswordRequest>()
            .AllowAnonymous()
            .WithName("ForgotPassword")
            .WithSummary("Email a password reset link. Always 202.");

        return group;
    }
}
