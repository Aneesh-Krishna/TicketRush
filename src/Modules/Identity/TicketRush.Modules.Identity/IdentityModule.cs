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
        RouteGroupBuilder group = endpoints.MapModuleGroup("identity", "Identity");

        // Placeholder so you can see the module is wired up. Replace in Phase 1.
        group.MapGet("/ping", () => TypedResults.Ok(new { module = "identity" }));

        return endpoints;
    }
}
