using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using TicketRush.BuildingBlocks.Http;

namespace TicketRush.Modules.Identity;

public static class IdentityModule
{
    /// <summary>Request body cap for every Identity endpoint (see MapIdentityModule).</summary>
    public const long MaxRequestBodySizeBytes = 16 * 1024;

    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Every IValidator<T> in this module, including internal ones (slices keep their validators internal).
        services.AddValidatorsFromAssembly(typeof(IdentityModule).Assembly, includeInternalTypes: true);

        // Phase 1: register this module's DbContext (schema "identity") and handlers here.
        // Settings classes: services.AddOptions<T>().BindConfiguration("Identity:...").ValidateDataAnnotations().ValidateOnStart().
        return services;
    }

    public static IEndpointRouteBuilder MapIdentityModule(this IEndpointRouteBuilder endpoints)
    {
        // /api/v1/identity/...
        // Every Identity endpoint is a credential flow (register, login, refresh, OTP, password reset), so the whole
        // group gets the strict per-IP auth limiter and a small body cap: none of these requests is more than a few
        // hundred bytes of JSON, so 16 KB leaves plenty of room and the global 1 MB limit would only help an attacker.
        RouteGroupBuilder group = endpoints.MapModuleGroup("identity", "Identity")
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithMaxRequestBodySize(MaxRequestBodySizeBytes);

        // Placeholder so you can see the module is wired up. Replace in Phase 1.
        // Public: a wiring smoke check that returns a constant and reads no data.
        group.MapGet("/ping", () => TypedResults.Ok(new { module = "identity" }))
            .AllowAnonymous();

        return endpoints;
    }
}
