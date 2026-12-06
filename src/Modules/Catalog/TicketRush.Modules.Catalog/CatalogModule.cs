using FluentValidation;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using TicketRush.BuildingBlocks.Http;
using TicketRush.BuildingBlocks.Persistence;
using TicketRush.Modules.Catalog.Authorization;
using TicketRush.Modules.Catalog.Data;
using TicketRush.Modules.Catalog.Features.Events;
using TicketRush.Modules.Catalog.Features.Events.CreateEvent;
using TicketRush.Modules.Catalog.Features.Events.DeleteEvent;
using TicketRush.Modules.Catalog.Features.Events.GetEvent;
using TicketRush.Modules.Catalog.Features.Events.ListEvents;
using TicketRush.Modules.Catalog.Features.Events.PublishEvent;
using TicketRush.Modules.Catalog.Features.Events.UpdateEvent;
using TicketRush.Modules.Catalog.Features.Tiers;
using TicketRush.Modules.Catalog.Features.Venues.CreateVenue;
using TicketRush.Modules.Catalog.Features.Venues.GetVenue;
using TicketRush.Modules.Catalog.Features.Venues.ListVenues;
using TicketRush.Modules.Catalog.Features.Venues.PublishVenue;

namespace TicketRush.Modules.Catalog;

public static class CatalogModule
{
    /// <summary>
    /// Body cap for event and tier requests: a few short fields. (Venue creation carries a whole seat map and keeps
    /// the Api's global 1 MB limit; the validator bounds sections, rows and seats.)
    /// </summary>
    public const long MaxEventRequestBodySizeBytes = 16 * 1024;

    /// <summary>
    /// The Catalog slices and their DbContext. Needs from the host: AddMarkets (every Catalog row belongs to a market),
    /// the Organizer/Admin policies (Identity registers them) and the "public" rate limiting policy.
    /// </summary>
    public static IServiceCollection AddCatalogModule(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Every IValidator<T> in this module, including internal ones (slices keep their validators internal).
        services.AddValidatorsFromAssembly(typeof(CatalogModule).Assembly, includeInternalTypes: true);

        services.AddCatalogDatabase();

        // Resource-based authorization: "is this caller the event's organizer?" (reads the sub claim only).
        services.AddSingleton<IAuthorizationHandler, EventOwnerAuthorizationHandler>();
        services.AddScoped<OwnedEvents>();

        // One handler per slice, scoped like the DbContext they use.
        services.AddScoped<CreateVenueHandler>();
        services.AddScoped<PublishVenueHandler>();
        services.AddScoped<GetVenueHandler>();
        services.AddScoped<ListVenuesHandler>();
        services.AddScoped<CreateEventHandler>();
        services.AddScoped<GetEventHandler>();
        services.AddScoped<UpdateEventHandler>();
        services.AddScoped<DeleteEventHandler>();
        services.AddScoped<PublishEventHandler>();
        services.AddScoped<ListEventsHandler>();
        services.AddScoped<PricingTierHandler>();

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

        // Public: a wiring smoke check that returns a constant and reads no data (tests use it as a cheap endpoint).
        group.MapGet("/ping", () => TypedResults.Ok(new { module = "catalog" }))
            .AllowAnonymous();

        // Venues and seat maps: admins create and publish them; anyone reads published ones.
        group.MapGroup("/venues")
            .MapCreateVenue()
            .MapPublishVenue()
            .MapGetVenue()
            .MapListVenues();

        // Events and their pricing tiers: organizers create them, only the owner changes them.
        group.MapGroup("/events")
            .WithMaxRequestBodySize(MaxEventRequestBodySizeBytes)
            .MapCreateEvent()
            .MapGetEvent()
            .MapUpdateEvent()
            .MapDeleteEvent()
            .MapPublishEvent()
            .MapListEvents()
            .MapPricingTiers();

        return endpoints;
    }
}
