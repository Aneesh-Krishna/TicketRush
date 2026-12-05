using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Validation;

namespace TicketRush.Modules.Identity.Features.ResendConfirmation;

internal static class ResendConfirmationEndpoint
{
    public static IEndpointRouteBuilder MapResendConfirmation(this IEndpointRouteBuilder group)
    {
        // Public: for users who can't sign in yet because the first link expired or got lost.
        // Always 202, whether or not the email has an (unconfirmed) account.
        group.MapPost("/resend-confirmation", async Task<Accepted> (
                ResendConfirmationRequest request, ResendConfirmationHandler handler, CancellationToken cancellationToken) =>
            {
                await handler.HandleAsync(request, cancellationToken);
                return TypedResults.Accepted((string?)null);
            })
            .WithRequestValidation<ResendConfirmationRequest>()
            .AllowAnonymous()
            .WithName("ResendConfirmation")
            .WithSummary("Send a new confirmation link. Always 202.");

        return group;
    }
}
