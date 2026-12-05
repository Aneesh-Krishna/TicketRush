using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace TicketRush.Api.Infrastructure.Security;

internal static class AuthorizationSetup
{
    /// <summary>
    /// Closed by default (OWASP API5, broken function level authorization). The fallback policy applies to every
    /// endpoint that says nothing about authorization, so a new endpoint requires a signed-in user unless someone
    /// deliberately writes <c>.AllowAnonymous()</c> on it, with a comment saying why.
    /// EndpointInventoryTests fails the build if an endpoint has neither, so the choice is always explicit.
    /// The fallback also covers requests that match no endpoint: an anonymous caller gets 401 for an unknown URL,
    /// not 404, so it can't tell protected routes from routes that don't exist.
    /// </summary>
    public static IServiceCollection AddTicketRushAuthorization(this IServiceCollection services)
    {
        // Phase 1 replaces this with JWT bearer (Identity module). Until then nobody can sign in: every request
        // is anonymous, so protected endpoints answer 401. The scheme exists only so a challenge has a handler.
        services.AddAuthentication(PlaceholderAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, PlaceholderAuthenticationHandler>(PlaceholderAuthenticationHandler.SchemeName, configureOptions: null);

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build());

        return services;
    }
}

/// <summary>
/// Stand-in until JWT bearer arrives in Phase 1: authenticates nobody (NoResult), answers a challenge with 401
/// and a forbid with 403, like a real scheme would.
/// </summary>
internal sealed class PlaceholderAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Placeholder";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());
}
