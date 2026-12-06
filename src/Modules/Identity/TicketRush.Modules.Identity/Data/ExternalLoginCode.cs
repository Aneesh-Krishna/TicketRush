namespace TicketRush.Modules.Identity.Data;

/// <summary>
/// The one-time code that hands a Google sign-in over to the web app. The callback redirects the browser to
/// <c>returnUrl?code=...</c>; the app POSTs the code to <c>/external/exchange</c> and gets the TicketRush tokens.
/// Tokens never travel in a URL (browser history, Referer headers, proxy logs), only this short-lived, single-use code.
/// Only <see cref="CodeHash"/> is stored: SHA-256 of the code's 32 random bytes (see ExternalLoginCodes).
/// </summary>
internal sealed class ExternalLoginCode
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    /// <summary>SHA-256 of the code's bytes: 32 bytes. Unique: the exchange looks the code up by it.</summary>
    public required byte[] CodeHash { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>The code works while now &lt; ExpiresAt (60 seconds after it was issued).</summary>
    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>Set by the one successful exchange; a used code never works again.</summary>
    public DateTimeOffset? ConsumedAt { get; init; }
}
