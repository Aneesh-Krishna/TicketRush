using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Identity.Features.ChangePassword;

internal static class ChangePasswordEndpoint
{
    public static IEndpointRouteBuilder MapChangePassword(this IEndpointRouteBuilder group)
    {
        // Signed in: the user id comes from the access token's sub claim, never from the body, so a caller can only
        // change their own password.
        group.MapPost("/change-password", async Task<Results<NoContent, ProblemHttpResult>> (
                ChangePasswordRequest request, ChangePasswordHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                if (!Guid.TryParse(httpContext.User.FindFirstValue(AppClaims.Subject), out Guid userId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                Result result = await handler.HandleAsync(userId, request, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
            })
            .WithRequestValidation<ChangePasswordRequest>()
            .RequireAuthorization()
            .WithName("ChangePassword")
            .WithSummary("Change your password. Signs out every session, this one included.");

        return group;
    }
}
