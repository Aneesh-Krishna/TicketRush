using System.Collections.Frozen;
using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

using Serilog.Context;

namespace TicketRush.BuildingBlocks.Markets;

/// <summary>
/// Decides which market a request runs in and stores it in the scoped <see cref="MarketContext"/>:
/// <list type="number">
/// <item>the <c>X-Market</c> header, if present. It must name a configured market (case ignored). An unknown value is
/// a 400; it never falls back to the host, so a typo can't silently land in another market;</item>
/// <item>otherwise the request's host, through <see cref="MarketResolutionOptions.Hosts"/>;</item>
/// <item>otherwise 400 ProblemDetails: there is no default market.</item>
/// </list>
/// Exempt: health probes and API docs (they serve no market's data), and requests that matched no endpoint (they serve
/// no data either, and keep the answer they had before markets: 401 anonymous, 404 signed in).
/// </summary>
/// <remarks>
/// A market is not an authorization boundary for callers: anyone may browse any market by sending its code. What it
/// guarantees is that one request reads and writes one market's data only. Ownership checks are still needed.
/// </remarks>
public sealed class MarketResolutionMiddleware(
    RequestDelegate next,
    MarketRegistry registry,
    IOptions<MarketResolutionOptions> options,
    IProblemDetailsService problemDetails)
{
    /// <summary>The market on logs (Serilog property) and traces (Activity tag).</summary>
    public const string LogPropertyName = "Market";
    public const string ActivityTagName = "ticketrush.market";

    // /health, /alive: probes (ServiceDefaults). /openapi, /scalar: API docs (Development only).
    private static readonly PathString[] ExemptPaths = ["/health", "/alive", "/openapi", "/scalar"];

    // host -> canonical market code. Fixed at startup, like the market list; the validator checked every target.
    private readonly FrozenDictionary<string, string> _hosts =
        options.Value.Hosts.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (IsExempt(context))
        {
            await next(context);
            return;
        }

        if (Resolve(context.Request) is not { } market)
        {
            await WriteProblemAsync(context);
            return;
        }

        context.RequestServices.GetRequiredService<MarketContext>().SetCurrent(market);
        Activity.Current?.SetTag(ActivityTagName, market);

        // The response depends on the market: a shared cache must not hand IN's response to a UK caller.
        context.Response.Headers.Append(HeaderNames.Vary, MarketResolutionOptions.HeaderName);

        using (LogContext.PushProperty(LogPropertyName, market))
        {
            await next(context);
        }
    }

    private static bool IsExempt(HttpContext context) =>
        context.GetEndpoint() is null
        || ExemptPaths.Any(path => context.Request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase));

    private string? Resolve(HttpRequest request)
    {
        StringValues header = request.Headers[MarketResolutionOptions.HeaderName];

        // Exactly one header value. Two values (or "IN,UK") is ambiguous: refuse rather than pick one.
        if (header.Count > 0)
        {
            return header.Count == 1 && registry.TryResolve(header[0], out string? fromHeader) ? fromHeader : null;
        }

        return _hosts.TryGetValue(request.Host.Host, out string? fromHost) ? fromHost : null;
    }

    private async Task WriteProblemAsync(HttpContext context)
    {
        bool sentHeader = context.Request.Headers.ContainsKey(MarketResolutionOptions.HeaderName);
        context.Response.StatusCode = StatusCodes.Status400BadRequest;

        // The received value is not echoed back: it's caller input, and the list of valid codes is what helps.
        await problemDetails.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = sentHeader ? "Unknown market." : "Market required.",
                Detail = $"Send one {MarketResolutionOptions.HeaderName} header with one of: {string.Join(", ", registry.Codes)}.",
            },
        });
    }
}

public static class MarketResolutionApplicationBuilderExtensions
{
    /// <summary>
    /// Resolves the request's market. After routing (it reads the matched endpoint), CORS (a preflight carries no
    /// X-Market) and authentication (the OIDC callback, a browser redirect from Google, is answered there and can't
    /// carry the header); before authorization and the endpoints, which depend on the market.
    /// </summary>
    public static IApplicationBuilder UseMarketResolution(this IApplicationBuilder app) =>
        app.UseMiddleware<MarketResolutionMiddleware>();
}
