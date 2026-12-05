using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Validation;

namespace TicketRush.Modules.Identity.Features.RequestOtp;

internal static class RequestOtpEndpoint
{
    public static IEndpointRouteBuilder MapRequestOtp(this IEndpointRouteBuilder group)
    {
        // Public: it starts a sign-in. Always 202 (account or not, over the per-email limit or not), so it can't be
        // used to find out which emails have accounts.
        group.MapPost("/otp/request", async Task<Accepted> (
                RequestOtpRequest request, RequestOtpHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                await handler.HandleAsync(request, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return TypedResults.Accepted((string?)null);
            })
            .WithRequestValidation<RequestOtpRequest>()
            .AllowAnonymous()
            .WithName("RequestOtp")
            .WithSummary("Email a 6-digit sign-in code (valid 5 minutes, replaces any earlier code). Always 202.");

        return group;
    }
}
