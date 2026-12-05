using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using TicketRush.BuildingBlocks.Http;
using TicketRush.BuildingBlocks.Persistence;
using TicketRush.Modules.Catalog.Data;

namespace TicketRush.Modules.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Every IValidator<T> in this module, including internal ones (slices keep their validators internal).
        services.AddValidatorsFromAssembly(typeof(CatalogModule).Assembly, includeInternalTypes: true);

        services.AddCatalogDatabase();

        // Phase 1: register this module's handlers here.
        // Settings classes: services.AddOptions<T>().BindConfiguration("Catalog:...").ValidateDataAnnotations().ValidateOnStart().
        return services;
    }

    /// <summary>
    /// Just the module's DbContext (schema "catalog"). Called by <see cref="AddCatalogModule"/>, and on its own by
    /// TicketRush.MigrationService, which migrates the schema but serves no endpoints.
    /// </summary>
    public static IServiceCollection AddCatalogDatabase(this IServiceCollection services) =>
        services.AddModuleDbContext<CatalogDbContext>(CatalogDbContext.Schema);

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
