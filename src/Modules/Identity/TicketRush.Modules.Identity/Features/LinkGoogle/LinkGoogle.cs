using System.Security.Claims;

using FluentValidation;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;

using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Contracts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.External;

namespace TicketRush.Modules.Identity.Features.LinkGoogle;

internal sealed record LinkGoogleRequest(string ReturnUrl);

internal sealed class LinkGoogleRequestValidator : AbstractValidator<LinkGoogleRequest>
{
    public LinkGoogleRequestValidator() =>
        RuleFor(request => request.ReturnUrl).NotEmpty().MaximumLength(ReturnUrlAllowList.MaxLength);
}

/// <summary>Where to send the browser to link Google.</summary>
internal sealed record ExternalChallengeResponse(string AuthorizationUrl);

internal static class LinkGoogleEndpoint
{
    public static IEndpointRouteBuilder MapLinkGoogle(this IEndpointRouteBuilder group)
    {
        // Signed in: only the account owner can attach a Google account to it. The user id comes from the access
        // token's sub, and travels to the callback inside the data-protected state, so it can't be swapped.
        group.MapPost("/external/google/link", async Task<Results<Ok<ExternalChallengeResponse>, ProblemHttpResult>> (
                LinkGoogleRequest request,
                ReturnUrlAllowList allowList,
                AppUserManager users,
                HttpContext httpContext) =>
            {
                if (!Guid.TryParse(httpContext.User.FindFirstValue(AppClaims.Subject), out Guid userId)
                    || await users.FindByIdAsync(userId.ToString("D")) is not AppUser user)
                {
                    return AccountErrors.UnknownUser.ToProblem();
                }

                if (allowList.Match(request.ReturnUrl) is not { } allowed)
                {
                    return AccountErrors.InvalidReturnUrl.ToProblem();
                }

                AuthenticationProperties properties = new() { RedirectUri = ExternalAuth.CompletionPath };
                properties.Items[ExternalAuth.ReturnUrlItem] = allowed.ToString();
                properties.Items[ExternalAuth.LinkUserIdItem] = user.Id.ToString("D");
                await httpContext.ChallengeAsync(ExternalAuth.GoogleScheme, properties);

                // The handler answered with a 302 to Google and set the correlation and nonce cookies. This POST
                // carries a bearer token or an antiforgery header, so a script sent it, and a script can't follow a
                // cross-origin redirect. Hand it the URL instead (the cookies stay on the response); it navigates there.
                string authorizationUrl = httpContext.Response.Headers.Location.ToString();
                httpContext.Response.Headers.Remove(HeaderNames.Location);
                return TypedResults.Ok(new ExternalChallengeResponse(authorizationUrl));
            })
            .WithRequestValidation<LinkGoogleRequest>()
            .RequireAuthorization()
            .WithName("LinkGoogle")
            .WithSummary("Start linking a Google account to yours. Returns the Google URL to navigate to; the callback lands on returnUrl?linked=google.");

        return group;
    }
}
