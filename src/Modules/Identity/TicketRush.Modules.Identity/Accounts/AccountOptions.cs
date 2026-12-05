using System.ComponentModel.DataAnnotations;

namespace TicketRush.Modules.Identity.Accounts;

/// <summary>
/// How long the single-use tokens in account emails stay valid (section "Identity:Tokens"). Defaults are the
/// production values. Short on purpose: a reset link sitting in an old mailbox should be useless.
/// </summary>
internal sealed class TokenLifetimeOptions
{
    public const string SectionName = "Identity:Tokens";

    [Range(typeof(TimeSpan), "00:05:00", "7.00:00:00")]
    public TimeSpan EmailConfirmation { get; init; } = TimeSpan.FromHours(24);

    [Range(typeof(TimeSpan), "00:05:00", "1.00:00:00")]
    public TimeSpan PasswordReset { get; init; } = TimeSpan.FromHours(1);
}

/// <summary>
/// Where the links in account emails point (section "Identity:Links"): the web app's pages, which read the token
/// from the URL and POST it to the API. Links never call the API directly with GET: mail scanners and link
/// previewers open every link in a message, and would use up a single-use token before the user clicks.
/// </summary>
internal sealed class AccountLinkOptions
{
    public const string SectionName = "Identity:Links";

    /// <summary>The web app's base URL, e.g. <c>https://app.ticketrush.example</c>.</summary>
    [Required]
    public Uri? AppBaseUrl { get; init; }

    /// <summary>Absolute http(s) URL with no query or fragment: links are built by appending a path to it.</summary>
    internal static bool IsValidBaseUrl(Uri? url) =>
        url is { IsAbsoluteUri: true, Query: "", Fragment: "" }
        && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp);
}
