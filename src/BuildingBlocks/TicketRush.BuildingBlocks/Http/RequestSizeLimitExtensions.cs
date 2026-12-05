using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;

namespace TicketRush.BuildingBlocks.Http;

public static class RequestSizeLimitExtensions
{
    /// <summary>
    /// Lowers the request body limit for an endpoint or a route group below the global one (Kestrel's
    /// MaxRequestBodySize, set in the Api). Routing applies it when the endpoint matches, before any body is read;
    /// a larger body then fails with 413 as soon as the endpoint reads it.
    /// Use it where requests are known to be small (credentials, ids, short commands): less work for an attacker
    /// to make us buffer and parse.
    /// </summary>
    public static TBuilder WithMaxRequestBodySize<TBuilder>(this TBuilder builder, long maxBytes)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        return builder.WithMetadata(new MaxRequestBodySizeMetadata(maxBytes));
    }

    private sealed record MaxRequestBodySizeMetadata(long? MaxRequestBodySize) : IRequestSizeLimitMetadata;
}
