using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;

namespace TicketRush.Modules.Identity.Features.ResetPassword;

internal static class ResetPasswordEndpoint
{
    public static IEndpointRouteBuilder MapResetPassword(this IEndpointRouteBuilder group)
    {
        // Public: the caller can't sign in (that's why they're resetting); the emailed token is the proof.
        group.MapPost("/reset-password", async Task<Results<NoContent, ProblemHttpResult>> (
                ResetPasswordRequest request, ResetPasswordHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                Result result = await handler.HandleAsync(request, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
            })
            .WithRequestValidation<ResetPasswordRequest>()
            .AllowAnonymous()
            .WithName("ResetPassword")
            .WithSummary("Set a new password with the token from the reset email.");

        return group;
    }
}
