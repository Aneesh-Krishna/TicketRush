using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;

namespace TicketRush.Modules.Identity.Features.Register;

internal static class RegisterEndpoint
{
    public static IEndpointRouteBuilder MapRegister(this IEndpointRouteBuilder group)
    {
        // Public: this is how an anonymous visitor gets an account.
        // 202, not 201: nothing usable exists yet (the email isn't confirmed), and the same 202 is returned for an
        // email that already has an account, so the response can't reveal which one it was.
        group.MapPost("/register", async Task<Results<Accepted, ProblemHttpResult>> (
                RegisterRequest request, RegisterHandler handler, CancellationToken cancellationToken) =>
            {
                Result result = await handler.HandleAsync(request, cancellationToken);
                return result.IsSuccess ? TypedResults.Accepted((string?)null) : result.ToProblem();
            })
            .WithRequestValidation<RegisterRequest>()
            .AllowAnonymous()
            .WithName("Register")
            .WithSummary("Create an account. Always 202: check the inbox for a confirmation link.");

        return group;
    }
}
