using Microsoft.AspNetCore.Identity;

namespace TicketRush.Modules.Identity.Data;

/// <summary>
/// A TicketRush account. Identity's <see cref="IdentityUser{TKey}"/> brings the email, password hash, security stamp,
/// lockout and confirmation columns; the key is a Guid (UUIDv7, set at registration) instead of Identity's string.
/// <see cref="IdentityUser{TKey}.UserName"/> is always the email: there is no separate user name to sign in with.
/// </summary>
internal sealed class AppUser : IdentityUser<Guid>
{
    public DateTimeOffset CreatedAt { get; init; }
}
