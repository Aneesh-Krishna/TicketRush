namespace TicketRush.Api.Infrastructure.Security;

internal static class AntiforgerySetup
{
    /// <summary>The header a browser client sends the antiforgery request token in.</summary>
    public const string HeaderName = "X-XSRF-TOKEN";

    /// <summary>
    /// The cookie half of the antiforgery pair. <c>__Host-</c>: the browser only accepts it over HTTPS, from this
    /// exact host (no Domain, so a sibling subdomain can't plant one), with Path=/.
    /// </summary>
    public const string CookieName = "__Host-antiforgery";

    /// <summary>
    /// Double-submit antiforgery for cookie-authenticated requests (CookieAntiforgeryFilter does the checking).
    /// The client gets a request token from GET /api/v1/identity/antiforgery and echoes it in <see cref="HeaderName"/>;
    /// the server compares it with the HttpOnly <see cref="CookieName"/> cookie and the signed-in user. A page on
    /// another site can make the browser send the cookies, but can't read the token, so it can't forge the header.
    /// Tokens are encrypted with Data Protection: Phase 4 (several instances) needs the shared key ring.
    /// </summary>
    public static IServiceCollection AddTicketRushAntiforgery(this IServiceCollection services) =>
        services.AddAntiforgery(options =>
        {
            options.HeaderName = HeaderName;
            options.Cookie.Name = CookieName;
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
}
