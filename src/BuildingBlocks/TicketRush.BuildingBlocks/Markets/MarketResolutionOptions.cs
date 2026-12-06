using Microsoft.Extensions.Options;

namespace TicketRush.BuildingBlocks.Markets;

/// <summary>How a request's market is found. Section <c>MarketResolution</c>. See <see cref="MarketResolutionMiddleware"/>.</summary>
public sealed class MarketResolutionOptions
{
    public const string SectionName = "MarketResolution";

    /// <summary>The request header that names the market. Wins over <see cref="Hosts"/>.</summary>
    public const string HeaderName = "X-Market";

    /// <summary>
    /// Fallback when there is no <see cref="HeaderName"/> header: host name (no port) to market code, e.g.
    /// <c>"in.ticketrush.com": "IN"</c>. For requests that can't carry a custom header, such as browser navigations
    /// and links in emails. Case-insensitive.
    /// </summary>
    public Dictionary<string, string> Hosts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Startup checks for the market setup as a whole: at least one market, and a host map that only points at configured
/// markets. (Each market's own code and settings are checked by <see cref="MarketOptionsValidator"/>.)
/// </summary>
internal sealed class MarketResolutionOptionsValidator(MarketRegistry registry) : IValidateOptions<MarketResolutionOptions>
{
    public ValidateOptionsResult Validate(string? name, MarketResolutionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];

        if (registry.Codes.Count == 0)
        {
            failures.Add($"{MarketOptions.SectionName} must configure at least one market, e.g. {MarketOptions.SectionName}:IN.");
        }

        foreach ((string host, string market) in options.Hosts)
        {
            if (!registry.TryResolve(market, out string? code) || !string.Equals(code, market, StringComparison.Ordinal))
            {
                failures.Add(
                    $"{MarketResolutionOptions.SectionName}:Hosts:{host} points at '{market}', which is not a configured market. Configured: {string.Join(", ", registry.Codes)}.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
