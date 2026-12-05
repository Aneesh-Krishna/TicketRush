using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using TicketRush.BuildingBlocks.Http;

namespace TicketRush.Modules.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Every IValidator<T> in this module, including internal ones (slices keep their validators internal).
        services.AddValidatorsFromAssembly(typeof(CatalogModule).Assembly, includeInternalTypes: true);

        // Phase 1: register this module's DbContext (schema "catalog") and handlers here.
        // Settings classes: services.AddOptions<T>().BindConfiguration("Catalog:...").ValidateDataAnnotations().ValidateOnStart().
        return services;
    }

    public static IEndpointRouteBuilder MapCatalogModule(this IEndpointRouteBuilder endpoints)
    {
        // /api/v1/catalog/...
        RouteGroupBuilder group = endpoints.MapModuleGroup("catalog", "Catalog");

        // Placeholder so you can see the module is wired up. Replace in Phase 1.
        // Public: a wiring smoke check that returns a constant and reads no data.
        group.MapGet("/ping", () => TypedResults.Ok(new { module = "catalog" }))
            .AllowAnonymous();

        return endpoints;
    }
}
