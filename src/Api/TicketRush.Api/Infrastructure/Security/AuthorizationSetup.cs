using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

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
        // Callers authenticate with a bearer JWT. The Identity module registers the handler and its validation rules
        // (AddIdentityModule); this only makes it the default, so authentication and 401 challenges use it.
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme);

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build());

        return services;
    }
}
