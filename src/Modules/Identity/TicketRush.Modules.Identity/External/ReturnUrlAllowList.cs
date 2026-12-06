using Microsoft.Extensions.Options;

namespace TicketRush.Modules.Identity.External;

/// <summary>
/// The open-redirect guard. A return URL is accepted only if it equals one of
/// <see cref="GoogleSignInOptions.AllowedReturnUrls"/> on scheme, host, port and path, and has no user info, query or
/// fragment. Exact matching on purpose: prefix or "same host" checks are what open redirects are made of
/// (<c>https://app.example.evil.com</c>, <c>https://app.example@evil.com</c>, <c>//evil.com</c>).
/// </summary>
internal sealed class ReturnUrlAllowList(IOptions<GoogleSignInOptions> options)
{
    /// <summary>Longer than any real return URL; refuses absurd input before parsing it.</summary>
    public const int MaxLength = 2048;

    /// <summary>The URL to redirect to, or null if <paramref name="returnUrl"/> is not on the list.</summary>
    public Uri? Match(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl) || returnUrl.Length > MaxLength
            || !Uri.TryCreate(returnUrl, UriKind.Absolute, out Uri? candidate)
            || !HasNoExtras(candidate))
        {
            return null;
        }

        return options.Value.AllowedReturnUrls.Any(allowed => Uri.Compare(
                allowed,
                candidate,
                UriComponents.SchemeAndServer | UriComponents.Path,
                UriFormat.UriEscaped,
                StringComparison.Ordinal) == 0)
            ? candidate
            : null;
    }

    /// <summary>For the startup check: absolute, https (http only on loopback), no user info, query or fragment.</summary>
    public static bool IsValidEntry(Uri? url) =>
        url is { IsAbsoluteUri: true }
        && HasNoExtras(url)
        && (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback));

    private static bool HasNoExtras(Uri url) =>
        url.UserInfo.Length == 0 && url.Query.Length == 0 && url.Fragment.Length == 0
        && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp);

    /// <summary><paramref name="returnUrl"/> with one query parameter added (it has no query: see <see cref="Match"/>).</summary>
    public static string WithParameter(Uri returnUrl, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(returnUrl);
        return $"{returnUrl.GetLeftPart(UriPartial.Path)}?{Uri.EscapeDataString(name)}={Uri.EscapeDataString(value)}";
    }
}
