namespace TicketRush.Api.Infrastructure.Security;

/// <summary>
/// Adds the security headers to every response, errors included:
/// <list type="bullet">
/// <item><c>X-Content-Type-Options: nosniff</c>: the browser must trust our Content-Type and never guess, so a
/// JSON body can't be "sniffed" into HTML or script.</item>
/// <item><c>Referrer-Policy: no-referrer</c>: links followed from our pages don't leak our URLs (which may hold ids)
/// to other sites.</item>
/// <item><c>Content-Security-Policy: frame-ancestors 'none'</c>: no site may put our pages (Scalar today, admin
/// pages later) in an iframe, which stops clickjacking.</item>
/// </list>
/// The headers are added in <c>OnStarting</c>, just before the response is sent, not when the request arrives:
/// the exception handler clears the response headers before writing its 500, and headers set early would be lost.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public const string ContentTypeOptions = "nosniff";
    public const string ReferrerPolicyHeaderName = "Referrer-Policy";
    public const string ReferrerPolicy = "no-referrer";
    public const string ContentSecurityPolicy = "frame-ancestors 'none'";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(
            static state =>
            {
                IHeaderDictionary headers = ((HttpResponse)state).Headers;
                headers.XContentTypeOptions = ContentTypeOptions;
                headers[ReferrerPolicyHeaderName] = ReferrerPolicy;
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
                return Task.CompletedTask;
            },
            context.Response);

        return next(context);
    }
}

internal static class SecurityHeadersSetup
{
    /// <summary>
    /// HSTS: tells browsers to use only HTTPS for this host for the next year, so a later http:// link can't be
    /// downgraded by someone on the network. Sent only on HTTPS responses, and never for localhost.
    /// Phase 4: TLS ends at Nginx, so the app sees plain HTTP and would never send this header. It needs
    /// ForwardedHeaders (X-Forwarded-Proto) to know the original request was HTTPS.
    /// </summary>
    public static IServiceCollection AddTicketRushHsts(this IServiceCollection services) =>
        services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.UseMiddleware<SecurityHeadersMiddleware>();

    /// <summary>
    /// Not in Development: browsers cache HSTS per host, and a cached entry for localhost would break every other
    /// http://localhost app on the developer's machine.
    /// </summary>
    public static WebApplication UseTicketRushHsts(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        return app;
    }
}
