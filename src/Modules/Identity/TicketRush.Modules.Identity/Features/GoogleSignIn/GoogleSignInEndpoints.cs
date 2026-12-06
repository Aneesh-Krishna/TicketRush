using System.Security.Claims;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.External;

namespace TicketRush.Modules.Identity.Features.GoogleSignIn;

/// <summary>
/// The two browser-facing steps of "Sign in with Google". Between them, the OIDC handler itself answers
/// <c>/signin-oidc</c>: it checks state and the correlation cookie, redeems the code (with the PKCE verifier) at
/// Google's token endpoint, validates the ID token and its nonce, and signs the result into the External cookie.
/// <code>
/// browser → GET  /external/google?returnUrl=…   → 302 to Google (code_challenge, state, nonce) + correlation/nonce cookies
/// browser → Google sign-in                       → 302 to /signin-oidc?code=…&amp;state=…
/// browser → GET  /signin-oidc                    → 302 to /external/google/callback + External cookie
/// browser → GET  /external/google/callback       → 302 to returnUrl?code=… (or ?error=…, or ?linked=google)
/// web app → POST /external/exchange {code}       → the TicketRush tokens
/// </code>
/// </summary>
internal static class GoogleSignInEndpoints
{
    public static IEndpointRouteBuilder MapGoogleSignIn(this IEndpointRouteBuilder group)
    {
        // Public: this is how someone without an account (or without a password) starts signing in.
        group.MapGet("/external/google", Results<ChallengeHttpResult, ProblemHttpResult> (
                [FromQuery] string? returnUrl,
                ReturnUrlAllowList allowList) =>
            {
                // The open-redirect guard runs before anything else: an unlisted returnUrl never reaches Google, so
                // it can never receive a one-time code.
                if (allowList.Match(returnUrl) is not { } allowed)
                {
                    return AccountErrors.InvalidReturnUrl.ToProblem();
                }

                // RedirectUri: where the OIDC handler sends the browser after /signin-oidc succeeded. The items travel
                // inside the data-protected state parameter, so nobody can change them on the way.
                AuthenticationProperties properties = new() { RedirectUri = ExternalAuth.CompletionPath };
                properties.Items[ExternalAuth.ReturnUrlItem] = allowed.ToString();
                return TypedResults.Challenge(properties, [ExternalAuth.GoogleScheme]);
            })
            .AllowAnonymous()
            .WithName("GoogleSignIn")
            .WithSummary("Start signing in with Google. Redirects to Google; returnUrl must be on the allow-list.");

        // Public: the browser arrives here from /signin-oidc. What proves who it is is the External cookie, which only
        // the OIDC handler can set, after it validated Google's ID token.
        group.MapGet("/external/google/callback", async Task<Results<RedirectHttpResult, ProblemHttpResult>> (
                GoogleCallbackHandler handler,
                ReturnUrlAllowList allowList,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                AuthenticateResult external = await httpContext.AuthenticateAsync(ExternalAuth.ExternalScheme);

                // Used once: the browser is told to delete the cookie whatever happens next. (A copied value would still
                // work until it expires, 5 minutes at most; it is HttpOnly and Secure, so script and plain HTTP can't
                // copy it.)
                await httpContext.SignOutAsync(ExternalAuth.ExternalScheme);

                if (!external.Succeeded || external.Principal is not { } principal || external.Properties is not { } properties)
                {
                    return AccountErrors.ExternalSignInExpired.ToProblem();
                }

                // Checked again (it was checked before the challenge): the allow-list may have changed since.
                string? returnUrl = properties.Items.TryGetValue(ExternalAuth.ReturnUrlItem, out string? value) ? value : null;
                if (allowList.Match(returnUrl) is not { } allowed)
                {
                    return AccountErrors.InvalidReturnUrl.ToProblem();
                }

                string? linkUserId = properties.Items.TryGetValue(ExternalAuth.LinkUserIdItem, out string? link) ? link : null;
                string target = await handler.HandleAsync(
                    GoogleIdentity.From(principal), linkUserId, allowed, httpContext.Connection.RemoteIpAddress, cancellationToken);
                return TypedResults.Redirect(target);
            })
            .AllowAnonymous()
            .WithName("GoogleSignInCallback")
            .WithSummary("Finishes a Google sign-in or link (reached from /signin-oidc). Redirects to the returnUrl with ?code=, ?linked=google or ?error=.")
            .ExcludeFromDescription();

        return group;
    }
}

/// <summary>What the callback needs from Google's validated ID token.</summary>
internal sealed record GoogleIdentity(string? Subject, string? Email, bool EmailVerified)
{
    /// <summary>OIDC Core: sub is at most 255 ASCII characters.</summary>
    public const int MaxSubjectLength = 255;

    public static GoogleIdentity From(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        // email_verified is a JSON boolean in Google's tokens (some older tokens used the string "true");
        // either way the claim value parses as a bool. Anything else counts as not verified.
        bool verified = bool.TryParse(principal.FindFirstValue("email_verified"), out bool value) && value;
        return new GoogleIdentity(principal.FindFirstValue("sub"), principal.FindFirstValue("email"), verified);
    }
}
