using Microsoft.AspNetCore.Http;

namespace TicketRush.BuildingBlocks.Http;

/// <summary>
/// Remembers, for one request, that its access token came from a cookie rather than the Authorization header.
/// The authentication handler (Identity's JwtBearer OnMessageReceived) marks the request; <see cref="CookieAntiforgeryFilter"/>
/// reads the mark to decide whether the request needs an antiforgery token.
/// <para>
/// Why it matters: the browser attaches cookies to every request on its own, including one a malicious page triggers
/// (CSRF). It never adds an Authorization header on its own, so a bearer request is always deliberate and needs no
/// antiforgery check.
/// </para>
/// </summary>
public static class CookieAuthentication
{
    // A private object as the key: nothing outside this class can read or forge the mark.
    private static readonly object MarkKey = new();

    public static void MarkTokenFromCookie(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Items[MarkKey] = true;
    }

    /// <summary>True when the request is signed in, and the token that signed it in came from a cookie.</summary>
    public static bool IsAuthenticatedByCookie(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.ContainsKey(MarkKey) && context.User.Identity?.IsAuthenticated == true;
    }
}
