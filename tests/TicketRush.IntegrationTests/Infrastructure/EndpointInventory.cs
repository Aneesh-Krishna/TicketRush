using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace TicketRush.IntegrationTests.Infrastructure;

internal static class EndpointInventory
{
    /// <summary>Every endpoint the Api mapped (starts the host if needed). Test-only endpoints are not included.</summary>
    public static IReadOnlyList<Endpoint> GetEndpoints(this WebApplicationFactory<Program> factory) =>
        factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;

    public static string RoutePattern(this Endpoint endpoint) =>
        (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? endpoint.DisplayName ?? "(unnamed endpoint)";

    /// <summary>
    /// True when the endpoint states its access rule: it requires authorization ([Authorize], RequireAuthorization,
    /// a policy) or is explicitly public (AllowAnonymous). Endpoints that state neither fall to the fallback policy,
    /// which is safe, but the inventory test wants every choice to be deliberate and visible in the code.
    /// </summary>
    public static bool DeclaresAccessRule(this Endpoint endpoint) =>
        endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
        || endpoint.Metadata.GetMetadata<IAuthorizeData>() is not null
        || endpoint.Metadata.GetMetadata<AuthorizationPolicy>() is not null;
}
