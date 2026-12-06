using Microsoft.AspNetCore.Http;

namespace TicketRush.Modules.Catalog.Common;

internal static class HttpLocations
{
    /// <summary>
    /// The URL of a resource created by a POST to a collection: the request's own path plus the new id
    /// (POST /api/v1/catalog/events -> /api/v1/catalog/events/{id}). Built from the matched path, so it keeps the
    /// API version the client called.
    /// </summary>
    public static string ChildOf(HttpRequest request, Guid id)
    {
        ArgumentNullException.ThrowIfNull(request);
        return $"{request.PathBase}{request.Path.Value?.TrimEnd('/')}/{id:D}";
    }
}
