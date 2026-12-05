using Asp.Versioning;
using Asp.Versioning.Builder;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace TicketRush.BuildingBlocks.Http;

public static class ModuleEndpointExtensions
{
    /// <summary>The version every module starts at.</summary>
    public static readonly ApiVersion V1 = new(1);

    /// <summary>
    /// Creates a module's route group at <c>/api/v{version}/{moduleRoute}</c>. Each module gets its own version set,
    /// so a module can add v2 of its endpoints without touching the others. Endpoints in the group serve v1 unless
    /// they say otherwise with <c>MapToApiVersion</c>. Every endpoint in the group gets
    /// <see cref="CookieAntiforgeryFilter"/>: cookie-authenticated state changes need an antiforgery token.
    /// </summary>
    /// <param name="moduleRoute">Lower-case route segment, e.g. <c>catalog</c>.</param>
    /// <param name="moduleName">Display name, used as the OpenAPI tag and the version set name, e.g. <c>Catalog</c>.</param>
    public static RouteGroupBuilder MapModuleGroup(this IEndpointRouteBuilder endpoints, string moduleRoute, string moduleName)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleRoute);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);

        IVersionedEndpointRouteBuilder versioned = endpoints.NewVersionedApi(moduleName);

        return versioned
            .MapGroup($"/api/v{{version:apiVersion}}/{moduleRoute}")
            .HasApiVersion(V1)
            .WithTags(moduleName)
            .AddEndpointFilter<CookieAntiforgeryFilter>()
            .WithMetadata(CookieAntiforgeryMetadata.Instance);
    }
}
