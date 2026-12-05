using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.Refresh;

internal static class RefreshEndpoint
{
    public static IEndpointRouteBuilder MapRefresh(this IEndpointRouteBuilder group)
    {
        // Public: it is called exactly when the access token has expired; the refresh token is the proof.
        // Body mode: the token is in the JSON body. Cookie mode: it is in the __Secure-refresh cookie, and the body is
        // ignored (it may be empty), so script on the page never handles a refresh token.
        group.MapPost("/refresh", async Task<Results<Ok<AuthTokensResponse>, Ok<CookieSessionResponse>, ProblemHttpResult, ValidationProblem>> (
                RefreshRequest? request,
                [FromQuery(Name = TokenDelivery.QueryName)] TokenDelivery? mode,
                IValidator<RefreshRequest> validator,
                RefreshHandler handler,
                TokenCookies cookies,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                TokenDelivery delivery = mode ?? TokenDelivery.Body;
                if (delivery.UsesCookies)
                {
                    // A missing cookie is an unknown token: the handler answers the usual 401.
                    request = new RefreshRequest(TokenCookies.ReadRefreshToken(httpContext.Request) ?? "");
                }
                else
                {
                    // Body mode validates like WithRequestValidation would; it can't be the filter, because in cookie
                    // mode there is no body to validate.
                    if (request is null)
                    {
                        return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                        {
                            [ValidationFilter<RefreshRequest>.MissingRequestKey] = ["A request body is required."],
                        });
                    }

                    FluentValidation.Results.ValidationResult validation = await validator.ValidateAsync(request, cancellationToken);
                    if (!validation.IsValid)
                    {
                        return TypedResults.ValidationProblem(validation.ToDictionary());
                    }
                }

                Result<AuthTokensResponse> result = await handler.HandleAsync(request, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return TokenDeliveryResults.Deliver(result, delivery, cookies, httpContext.Response, clearCookiesOnFailure: true);
            })
            .ProducesValidationProblem()
            .AllowAnonymous()
            .WithName("Refresh")
            .WithSummary("Swap a refresh token for a new access token and a new refresh token. The old one stops working. ?mode=cookie reads and sets HttpOnly cookies.");

        return group;
    }
}
