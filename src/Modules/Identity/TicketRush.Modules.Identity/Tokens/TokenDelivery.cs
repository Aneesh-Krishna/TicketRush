using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

using TicketRush.BuildingBlocks.Results;

namespace TicketRush.Modules.Identity.Tokens;

/// <summary>
/// How a sign-in endpoint (login, refresh, OTP verify) hands the tokens to the client, from <c>?mode=</c>:
/// <list type="bullet">
/// <item>absent or <c>body</c>: in the JSON body. For mobile apps and services, which send the access token back in the
/// Authorization header.</item>
/// <item><c>cookie</c>: in HttpOnly cookies (<see cref="TokenCookies"/>). For the browser app: script on the page
/// (including injected script, XSS) never sees a token. The price is CSRF, handled by antiforgery tokens.</item>
/// </list>
/// Anything else is a 400: minimal APIs call <see cref="TryParse"/> and reject the request when it returns false.
/// </summary>
internal readonly record struct TokenDelivery(bool UsesCookies)
{
    public const string QueryName = "mode";

    public static readonly TokenDelivery Body = new(UsesCookies: false);
    public static readonly TokenDelivery Cookie = new(UsesCookies: true);

    public static bool TryParse(string? value, out TokenDelivery delivery)
    {
        // Exact, lower-case values only: one spelling per mode.
        switch (value)
        {
            case null or "" or "body":
                delivery = Body;
                return true;
            case "cookie":
                delivery = Cookie;
                return true;
            default:
                delivery = default;
                return false;
        }
    }
}

/// <summary>Turns a sign-in result into the response for the chosen <see cref="TokenDelivery"/>.</summary>
internal static class TokenDeliveryResults
{
    public static Results<Ok<AuthTokensResponse>, Ok<CookieSessionResponse>, ProblemHttpResult, ValidationProblem> Deliver(
        Result<AuthTokensResponse> result, TokenDelivery delivery, TokenCookies cookies, HttpResponse response, bool clearCookiesOnFailure = false)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(cookies);
        ArgumentNullException.ThrowIfNull(response);

        if (!result.IsSuccess)
        {
            // A refresh that failed in cookie mode leaves the browser holding dead tokens: remove them.
            if (delivery.UsesCookies && clearCookiesOnFailure)
            {
                cookies.Clear(response);
            }

            return result.ToProblem();
        }

        AuthTokensResponse tokens = result.Value;
        if (!delivery.UsesCookies)
        {
            return TypedResults.Ok(tokens);
        }

        cookies.Append(response, tokens);
        return TypedResults.Ok(new CookieSessionResponse(CookieSessionResponse.CookieTokenType, tokens.ExpiresIn, tokens.RefreshTokenExpiresAt));
    }
}

/// <summary>
/// The body in cookie mode: no tokens (they are in HttpOnly cookies), only what the client needs to schedule its next
/// refresh. <paramref name="ExpiresIn"/> is the access token's lifetime in seconds.
/// </summary>
internal sealed record CookieSessionResponse(string TokenType, int ExpiresIn, DateTimeOffset RefreshTokenExpiresAt)
{
    public const string CookieTokenType = "Cookie";
}
