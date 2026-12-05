namespace TicketRush.Api.Infrastructure.Security;

internal static class KestrelSetup
{
    /// <summary>
    /// Global cap on a request body: 1 MB. Nothing in the API takes more today (venue images will go straight to
    /// blob storage, not through this host). Endpoints that only take small JSON lower it further with
    /// <c>WithMaxRequestBodySize</c> (see IdentityModule). A bigger body gets 413 as soon as the endpoint reads it.
    /// </summary>
    public const long MaxRequestBodySizeBytes = 1024 * 1024;

    public static WebApplicationBuilder ConfigureTicketRushKestrel(this WebApplicationBuilder builder)
    {
        builder.WebHost.ConfigureKestrel(options =>
        {
            // No "Server: Kestrel" header: it tells an attacker which stack (and which CVE list) to try.
            options.AddServerHeader = false;

            options.Limits.MaxRequestBodySize = MaxRequestBodySizeBytes;
        });

        return builder;
    }
}
