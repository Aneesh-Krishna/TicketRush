using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.Configuration;

namespace TicketRush.BuildingBlocks.Markets;

/// <summary>
/// The markets this host serves: the child sections of <c>Markets</c> in configuration (<c>Markets:IN</c>,
/// <c>Markets:UK</c>, ...). Read once at startup; adding or removing a market needs a restart. (A market's
/// settings, <see cref="MarketOptions"/>, do reload.)
/// </summary>
public sealed class MarketRegistry
{
    // Case-insensitive lookup, canonical (as configured) value: "in" resolves to "IN".
    private readonly FrozenDictionary<string, string> _codes;

    public MarketRegistry(IEnumerable<string> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);

        _codes = codes.Distinct(StringComparer.OrdinalIgnoreCase)
            .ToFrozenDictionary(code => code, code => code, StringComparer.OrdinalIgnoreCase);
        Codes = [.. _codes.Values.Order(StringComparer.Ordinal)];
    }

    /// <summary>Every configured market code, sorted.</summary>
    public IReadOnlyList<string> Codes { get; }

    public static MarketRegistry FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new MarketRegistry(configuration.GetSection(MarketOptions.SectionName).GetChildren().Select(section => section.Key));
    }

    /// <summary>
    /// The configured market code that <paramref name="candidate"/> names, ignoring case. False for anything that is
    /// not a configured market (unknown, empty, too long, not letters).
    /// </summary>
    public bool TryResolve(string? candidate, [NotNullWhen(true)] out string? code)
    {
        code = null;

        // Length first: a header value can be up to Kestrel's limit, and nothing but two letters can match.
        return candidate is { Length: MarketCode.Length } && _codes.TryGetValue(candidate, out code);
    }
}
