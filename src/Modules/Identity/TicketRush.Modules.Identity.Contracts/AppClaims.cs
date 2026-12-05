namespace TicketRush.Modules.Identity.Contracts;

/// <summary>
/// The claims in a TicketRush access token, by their JWT names. Inbound claim mapping is off
/// (<c>MapInboundClaims = false</c>), so <c>HttpContext.User</c> carries exactly these names, not the long
/// <c>http://schemas.xmlsoap.org/...</c> URIs. Read them with these constants, never with <c>ClaimTypes.*</c>.
/// </summary>
public static class AppClaims
{
    /// <summary>The user id (a Guid, "D" format). Also the principal's name claim.</summary>
    public const string Subject = "sub";

    /// <summary>Unique id of this token: lets a log line or a future deny-list name one token.</summary>
    public const string TokenId = "jti";

    /// <summary>One claim per role (<see cref="AppRoles"/>). The principal's role claim, so policies' RequireRole works.</summary>
    public const string Role = "role";

    /// <summary>"true" when the email is confirmed. Always true today (login needs a confirmed email).</summary>
    public const string EmailVerified = "email_verified";
}
