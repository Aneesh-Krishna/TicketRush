using Microsoft.Extensions.Options;
using Microsoft.FeatureManagement;

namespace TicketRush.BuildingBlocks.Markets;

/// <summary>Feature flag names. One constant per flag, so a typo is a compile error, not a flag that is always off.</summary>
public static class MarketFeatures
{
    /// <summary>Queue buyers before a high-demand on-sale (Phase 2).</summary>
    public const string WaitingRoom = "WaitingRoom";
}

/// <summary>
/// Turns a feature on per market. A flag declared with this filter
/// (<c>FeatureManagement:WaitingRoom:EnabledFor:0:Name = Market</c>) is on only when the current market's settings
/// say so (<c>Markets:IN:Features:WaitingRoom = true</c>). No market, or the market doesn't mention the flag: off.
/// Scoped (AddScopedFeatureManagement), because it reads the request's <see cref="IMarketContext"/>.
/// </summary>
/// <remarks>Check flags with <c>IFeatureManagerSnapshot</c>: it evaluates each flag once per request.</remarks>
[FilterAlias(Alias)]
internal sealed class MarketFeatureFilter(IMarketContext market, IOptionsMonitor<MarketOptions> markets) : IFeatureFilter
{
    public const string Alias = "Market";

    public Task<bool> EvaluateAsync(FeatureFilterEvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        bool enabled = market.Current is { } code && markets.Get(code).IsFeatureEnabled(context.FeatureName);
        return Task.FromResult(enabled);
    }
}
