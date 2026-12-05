using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;

namespace TicketRush.Modules.Identity.Features.ConfirmEmail;

internal static class ConfirmEmailEndpoint
{
    public static IEndpointRouteBuilder MapConfirmEmail(this IEndpointRouteBuilder group)
    {
        // Public: the user can't sign in until this succeeds; the token in the body is the proof.
        // POST, not GET: the web app's /confirm-email page posts the token, so a mail scanner that opens the link
        // only loads the page and doesn't confirm anything.
        group.MapPost("/confirm-email", async Task<Results<NoContent, ProblemHttpResult>> (
                ConfirmEmailRequest request, ConfirmEmailHandler handler) =>
            {
                Result result = await handler.HandleAsync(request);
                return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
            })
            .WithRequestValidation<ConfirmEmailRequest>()
            .AllowAnonymous()
            .WithName("ConfirmEmail")
            .WithSummary("Confirm an email address with the token from the confirmation email.");

        return group;
    }
}
