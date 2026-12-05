using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using TicketRush.BuildingBlocks.Http;
using TicketRush.BuildingBlocks.Persistence;
using TicketRush.Modules.Identity.Data;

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

        services.AddIdentityDatabase();

        // Phase 1: register this module's handlers here.
        // Settings classes: services.AddOptions<T>().BindConfiguration("Identity:...").ValidateDataAnnotations().ValidateOnStart().
        return services;
    }

    /// <summary>
    /// Just the module's DbContext (schema "identity"). Called by <see cref="AddIdentityModule"/>, and on its own by
    /// TicketRush.MigrationService, which migrates the schema but serves no endpoints.
    /// </summary>
    public static IServiceCollection AddIdentityDatabase(this IServiceCollection services) =>
        services.AddModuleDbContext<IdentityDbContext>(IdentityDbContext.Schema);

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
