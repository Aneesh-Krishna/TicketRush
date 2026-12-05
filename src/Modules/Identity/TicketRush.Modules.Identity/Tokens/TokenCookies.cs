using Microsoft.AspNetCore.Http;

namespace TicketRush.Modules.Identity.Tokens;

/// <summary>
/// The two token cookies of cookie mode (<see cref="TokenDelivery.Cookie"/>). Both are HttpOnly (no script can read
/// them, so XSS can't steal a token), Secure (HTTPS only) and SameSite=Strict (the browser doesn't send them on
/// requests started by another site, the first line of defence against CSRF; antiforgery tokens are the second).
/// <list type="bullet">
/// <item><see cref="AccessCookieName"/>: <c>__Host-</c> prefix, Path=/. The browser enforces the prefix: Secure, no
/// Domain, Path=/. So only this exact host can set it, and a compromised sibling subdomain can't plant one.</item>
/// <item><see cref="RefreshCookieName"/>: <c>__Secure-</c> prefix (Secure required), Path = the refresh endpoint, so
/// the long-lived refresh token travels on exactly one kind of request instead of every API call. (<c>__Host-</c>
/// would forbid that path.)</item>
/// </list>
/// Max-Age (relative), not Expires (absolute): it doesn't depend on the client's clock being right.
/// </summary>
internal sealed class TokenCookies(TimeProvider timeProvider)
{
    public const string AccessCookieName = "__Host-access";
    public const string RefreshCookieName = "__Secure-refresh";

    /// <summary>The refresh endpoint's path (v1). IdentityModule's route group and RefreshEndpoint must produce it.</summary>
    public const string RefreshCookiePath = "/api/v1/identity/refresh";

    public void Append(HttpResponse response, AuthTokensResponse tokens)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(tokens);

        response.Cookies.Append(AccessCookieName, tokens.AccessToken, Options("/", TimeSpan.FromSeconds(tokens.ExpiresIn)));

        TimeSpan refreshMaxAge = tokens.RefreshTokenExpiresAt - timeProvider.GetUtcNow();
        response.Cookies.Append(RefreshCookieName, tokens.RefreshToken, Options(RefreshCookiePath, refreshMaxAge));
    }

    /// <summary>Tells the browser to drop both cookies. Same name, path and flags, or it wouldn't match them.</summary>
    public void Clear(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        response.Cookies.Delete(AccessCookieName, Options("/", maxAge: null));
        response.Cookies.Delete(RefreshCookieName, Options(RefreshCookiePath, maxAge: null));
    }

    public static string? ReadAccessToken(HttpRequest request) => Read(request, AccessCookieName);

    public static string? ReadRefreshToken(HttpRequest request) => Read(request, RefreshCookieName);

    private static string? Read(HttpRequest request, string name)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies.TryGetValue(name, out string? value) && !string.IsNullOrEmpty(value) ? value : null;
    }

    private static CookieOptions Options(string path, TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = path,
        MaxAge = maxAge,

        // Strictly necessary (it is the session): never held back by a cookie-consent policy.
        IsEssential = true,
    };
}
