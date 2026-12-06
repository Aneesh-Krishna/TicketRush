using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace TicketRush.Modules.Identity.External;

/// <summary>
/// Google sign-in settings (section "Identity:Google"). <see cref="ClientId"/> and <see cref="ClientSecret"/> come
/// from user-secrets or the AppHost's "google-client-*" parameters, never appsettings.json.
/// </summary>
internal sealed class GoogleSignInOptions
{
    public const string SectionName = "Identity:Google";

    /// <summary>The only environment where <see cref="MetadataAddress"/> may be set (the integration tests).</summary>
    public const string TestingEnvironment = "Testing";

    /// <summary>The OAuth client id from the Google Cloud console. Also the <c>aud</c> every ID token must carry.</summary>
    public string? ClientId { get; init; }

    /// <summary>The OAuth client secret. Sent only to Google's token endpoint, server to server.</summary>
    public string? ClientSecret { get; init; }

    /// <summary>
    /// Where the browser may be sent back to after a Google sign-in (absolute URLs, matched exactly on scheme, host,
    /// port and path). Anything else is refused before the challenge starts: an open redirect here would hand the
    /// one-time code to an attacker's page.
    /// </summary>
    public List<Uri> AllowedReturnUrls { get; init; } = [];

    /// <summary>
    /// Test-only override of Google's discovery document, pointing the handler at the fake issuer. Must be empty in
    /// every environment but <see cref="TestingEnvironment"/>: the app refuses to start otherwise, so a stray setting
    /// can never make production trust tokens from anyone but Google.
    /// </summary>
    public Uri? MetadataAddress { get; init; }
}

/// <summary>Fails startup on missing credentials, a bad allow-list, or a MetadataAddress outside Testing.</summary>
internal sealed class GoogleSignInOptionsValidator(IHostEnvironment environment) : IValidateOptions<GoogleSignInOptions>
{
    public ValidateOptionsResult Validate(string? name, GoogleSignInOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> failures = [];
        const string section = GoogleSignInOptions.SectionName;

        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            failures.Add($"{section}:{nameof(GoogleSignInOptions.ClientId)} is required (user-secrets or the AppHost parameter google-client-id).");
        }

        if (string.IsNullOrWhiteSpace(options.ClientSecret))
        {
            failures.Add($"{section}:{nameof(GoogleSignInOptions.ClientSecret)} is required (user-secrets or the AppHost parameter google-client-secret).");
        }

        if (options.AllowedReturnUrls.Count == 0)
        {
            failures.Add($"{section}:{nameof(GoogleSignInOptions.AllowedReturnUrls)} needs at least one URL.");
        }
        else if (options.AllowedReturnUrls.Any(url => !ReturnUrlAllowList.IsValidEntry(url)))
        {
            failures.Add($"{section}:{nameof(GoogleSignInOptions.AllowedReturnUrls)} entries must be absolute https URLs (http only for localhost) with no user info, query or fragment.");
        }

        if (options.MetadataAddress is not null && !environment.IsEnvironment(GoogleSignInOptions.TestingEnvironment))
        {
            failures.Add($"{section}:{nameof(GoogleSignInOptions.MetadataAddress)} is a test-only setting and must not be set in the {environment.EnvironmentName} environment.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
