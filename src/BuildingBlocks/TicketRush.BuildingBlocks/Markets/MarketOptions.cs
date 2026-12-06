using Microsoft.Extensions.Options;

namespace TicketRush.BuildingBlocks.Markets;

/// <summary>
/// One market's settings, section <c>Markets:{code}</c>. Named options: the name is the market code. Read them with
/// <c>IOptionsMonitor&lt;MarketOptions&gt;.Get(marketContext.Current)</c>, never <c>IOptions&lt;MarketOptions&gt;</c>
/// (the unnamed instance belongs to no market, and asking for it throws). Every configured market is validated when
/// the host starts.
/// </summary>
public sealed class MarketOptions
{
    public const string SectionName = "Markets";

    public const int MinTicketsPerOrder = 1;
    public const int MaxTicketsPerOrderLimit = 50;

    /// <summary>ISO 4217 currency code that prices in this market are in, e.g. <c>INR</c>.</summary>
    public string Currency { get; set; } = "";

    /// <summary>
    /// IANA time zone id, e.g. <c>Asia/Kolkata</c>: event times are shown, and "today" is decided, in this zone.
    /// Must be known to the server's time zone database.
    /// </summary>
    public string TimeZone { get; set; } = "";

    /// <summary>The most tickets one order may hold in this market.</summary>
    public int MaxTicketsPerOrder { get; set; }

    /// <summary>
    /// Feature flags for this market (<c>Markets:IN:Features:WaitingRoom = true</c>). Read them through
    /// <c>IFeatureManagerSnapshot</c>, not from here: <see cref="MarketFeatureFilter"/> uses this.
    /// </summary>
    public Dictionary<string, bool> Features { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The market's time zone. Validated at startup, so it resolves.</summary>
    public TimeZoneInfo GetTimeZone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZone);

    /// <summary>True only if this market turns <paramref name="feature"/> on. Missing means off.</summary>
    public bool IsFeatureEnabled(string feature) =>
        Features.Any(flag => flag.Value && string.Equals(flag.Key, feature, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Validates each market's <see cref="MarketOptions"/> (the options name is the market code). Every message names
/// the full setting key, e.g. <c>Markets:IN:Currency</c>, so a bad deploy says exactly what to fix.
/// </summary>
internal sealed class MarketOptionsValidator(MarketRegistry registry) : IValidateOptions<MarketOptions>
{
    public ValidateOptionsResult Validate(string? name, MarketOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrEmpty(name))
        {
            return ValidateOptionsResult.Fail(
                "MarketOptions are per market: use IOptionsMonitor<MarketOptions>.Get(marketCode), not IOptions<MarketOptions>.");
        }

        // Each configured market is checked here (ValidateOnStart runs this once per market), including the shape of
        // its code, the section's key.
        if (!MarketCode.IsWellFormed(name))
        {
            return ValidateOptionsResult.Fail(
                $"{MarketOptions.SectionName}:{name} is not a valid market code: use {MarketCode.Length} upper-case letters, e.g. IN.");
        }

        if (!registry.TryResolve(name, out string? code) || !string.Equals(code, name, StringComparison.Ordinal))
        {
            return ValidateOptionsResult.Fail($"'{name}' is not a configured market. Configured: {string.Join(", ", registry.Codes)}.");
        }

        string prefix = $"{MarketOptions.SectionName}:{code}";
        List<string> failures = [];

        if (options.Currency is not { Length: 3 } currency || !currency.All(char.IsAsciiLetterUpper))
        {
            failures.Add($"{prefix}:{nameof(MarketOptions.Currency)} must be a 3-letter ISO 4217 code in upper case, e.g. INR.");
        }

        if (string.IsNullOrWhiteSpace(options.TimeZone) || !TimeZoneInfo.TryFindSystemTimeZoneById(options.TimeZone, out _))
        {
            failures.Add($"{prefix}:{nameof(MarketOptions.TimeZone)} must be a time zone id this server knows, e.g. Asia/Kolkata.");
        }

        if (options.MaxTicketsPerOrder is < MarketOptions.MinTicketsPerOrder or > MarketOptions.MaxTicketsPerOrderLimit)
        {
            failures.Add(
                $"{prefix}:{nameof(MarketOptions.MaxTicketsPerOrder)} must be between {MarketOptions.MinTicketsPerOrder} and {MarketOptions.MaxTicketsPerOrderLimit}.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
