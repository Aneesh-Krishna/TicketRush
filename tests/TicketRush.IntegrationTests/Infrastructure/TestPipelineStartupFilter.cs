using System.Net;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.FeatureManagement;

using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.IntegrationTests.Infrastructure;

/// <summary>
/// Test-only additions in front of the Api's real pipeline. Nothing here exists in the Api itself.
/// <list type="bullet">
/// <item>TestServer has no sockets, so it sets <c>Connection.LocalPort</c> the way Kestrel would: the public port,
/// or the port named in <see cref="LocalPortHeader"/>. It also has no client address; <see cref="RemoteIpHeader"/>
/// sets one, so rate limiting tests can act as different clients.</item>
/// <item>Test endpoints for behaviour no real endpoint has yet (a throwing endpoint, one that reads a body, one
/// that requires a user). The endpoint is set on the request here, before the pipeline; routing then skips
/// matching ("an endpoint is already set") and every middleware sees it as if routing had picked it, metadata
/// included. So it runs inside the Api's correlation, logging, exception, CORS, rate limiting and authorization
/// middleware, exactly like a real endpoint. These endpoints are not in the EndpointDataSource, so the endpoint
/// inventory test doesn't see them, and they don't go through the per-endpoint request size limit (routing
/// applies that when it matches).</item>
/// </list>
/// </summary>
internal sealed class TestPipelineStartupFilter : IStartupFilter
{
    public const string LocalPortHeader = "X-Test-Local-Port";
    public const string RemoteIpHeader = "X-Test-Remote-Ip";

    /// <summary>Anonymous endpoint that throws <see cref="ExceptionMessage"/>.</summary>
    public const string ThrowPath = "/__test/throw";

    /// <summary>Anonymous endpoint that reads the whole request body and returns 200 with its length.</summary>
    public const string ReadBodyPath = "/__test/read-body";

    /// <summary>Endpoint with no authorization metadata, so the fallback policy applies. Returns 200 if allowed.</summary>
    public const string ProtectedPath = "/__test/protected";

    /// <summary>Endpoint that requires the Admin policy. Returns 200 if allowed.</summary>
    public const string AdminPath = "/__test/admin";

    /// <summary>Anonymous endpoint that returns "{market} {currency}": the request's market and one of its settings.</summary>
    public const string MarketPath = "/__test/market";

    /// <summary>Anonymous endpoint that returns "on" or "off": the WaitingRoom flag for the request's market.</summary>
    public const string WaitingRoomPath = "/__test/waiting-room";

    /// <summary>The exception message. Tests check it is logged but never sent to the client.</summary>
    public const string ExceptionMessage = "Npgsql: password authentication failed for user 'ticketrush_admin' at 10.0.3.7";

    private static readonly Dictionary<string, Endpoint> TestEndpoints = new(StringComparer.OrdinalIgnoreCase)
    {
        [ThrowPath] = CreateEndpoint(
            ThrowPath,
            _ => throw new InvalidOperationException(ExceptionMessage),
            new AllowAnonymousAttribute()),

        [ReadBodyPath] = CreateEndpoint(
            ReadBodyPath,
            async context =>
            {
                using MemoryStream body = new();
                await context.Request.Body.CopyToAsync(body, context.RequestAborted);
                await context.Response.WriteAsync(body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), context.RequestAborted);
            },
            new AllowAnonymousAttribute()),

        [ProtectedPath] = CreateEndpoint(ProtectedPath, context => context.Response.WriteAsync("secret", context.RequestAborted)),

        [AdminPath] = CreateEndpoint(
            AdminPath,
            context => context.Response.WriteAsync("admin", context.RequestAborted),
            new AuthorizeAttribute(TicketRush.Modules.Identity.Contracts.AppPolicies.Admin)),

        [MarketPath] = CreateEndpoint(
            MarketPath,
            context =>
            {
                string market = context.RequestServices.GetRequiredService<IMarketContext>().Current ?? "none";
                string currency = context.RequestServices.GetRequiredService<IOptionsMonitor<MarketOptions>>().Get(market).Currency;
                return context.Response.WriteAsync($"{market} {currency}", context.RequestAborted);
            },
            new AllowAnonymousAttribute()),

        [WaitingRoomPath] = CreateEndpoint(
            WaitingRoomPath,
            async context =>
            {
                IFeatureManagerSnapshot features = context.RequestServices.GetRequiredService<IFeatureManagerSnapshot>();
                bool enabled = await features.IsEnabledAsync(MarketFeatures.WaitingRoom, context.RequestAborted);
                await context.Response.WriteAsync(enabled ? "on" : "off", context.RequestAborted);
            },
            new AllowAnonymousAttribute()),
    };

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            context.Connection.LocalPort =
                int.TryParse(context.Request.Headers[LocalPortHeader], out int port) ? port : TicketRushApiFactory.PublicPort;

            if (IPAddress.TryParse(context.Request.Headers[RemoteIpHeader], out IPAddress? remoteIp))
            {
                context.Connection.RemoteIpAddress = remoteIp;
            }

            if (TestEndpoints.TryGetValue(context.Request.Path, out Endpoint? endpoint))
            {
                context.SetEndpoint(endpoint);
            }

            return nextMiddleware(context);
        });

        next(app);
    };

    private static RouteEndpoint CreateEndpoint(string path, RequestDelegate handler, params object[] metadata) =>
        new(handler, RoutePatternFactory.Parse(path), order: 0, new EndpointMetadataCollection(metadata), displayName: $"Test: {path}");
}
