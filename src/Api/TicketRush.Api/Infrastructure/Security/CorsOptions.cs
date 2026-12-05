using Microsoft.Extensions.Options;

namespace TicketRush.Api.Infrastructure.Security;

/// <summary>
/// Which browser origins may call the API (section "Cors"). Not the framework's
/// Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions: that one is built from this in <see cref="CorsSetup"/>.
/// Empty (the default) means no cross-origin browser calls at all. Add the SPA's origin per environment, e.g.
/// <c>Cors__AllowedOrigins__0=https://app.ticketrush.example</c>.
/// </summary>
public sealed class CorsOptions
{
    public const string SectionName = "Cors";

    /// <summary>Exact origins: scheme, host and port if not the default, no path, no trailing slash, no wildcards.</summary>
    public IReadOnlyList<string> AllowedOrigins { get; init; } = [];
}

/// <summary>
/// Fails startup (ValidateOnStart) on an origin list that would open the API wider than intended:
/// <c>*</c> or <c>https://*.example.com</c> (any site could call us with the user's browser), an empty entry
/// (usually a broken environment variable), or a value that is not a bare origin (a path or trailing slash never
/// matches the browser's Origin header, so the entry would silently do nothing).
/// </summary>
internal sealed class CorsOptionsValidator : IValidateOptions<CorsOptions>
{
    public ValidateOptionsResult Validate(string? name, CorsOptions options)
    {
        List<string> failures = [];

        for (int i = 0; i < options.AllowedOrigins.Count; i++)
        {
            string? origin = options.AllowedOrigins[i];
            string key = $"{CorsOptions.SectionName}:{nameof(CorsOptions.AllowedOrigins)}:{i}";

            if (string.IsNullOrWhiteSpace(origin))
            {
                failures.Add($"{key} is empty.");
            }
            else if (origin.Contains('*', StringComparison.Ordinal))
            {
                failures.Add($"{key} is '{origin}'. Wildcards are not allowed: list each origin explicitly.");
            }
            else if (!IsBareOrigin(origin))
            {
                failures.Add($"{key} is '{origin}'. It must be an http(s) origin such as https://app.example.com: no path, query or trailing slash.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    // "https://app.example.com" round-trips through Uri unchanged; "https://app.example.com/" or ".../path" don't.
    private static bool IsBareOrigin(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && string.Equals(uri.GetLeftPart(UriPartial.Authority), value, StringComparison.OrdinalIgnoreCase);
}
