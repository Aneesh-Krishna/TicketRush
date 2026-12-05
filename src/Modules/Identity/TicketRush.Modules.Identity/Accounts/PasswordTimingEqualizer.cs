using Microsoft.AspNetCore.Identity;

using TicketRush.Modules.Identity.Data;

namespace TicketRush.Modules.Identity.Accounts;

/// <summary>
/// Hashing a password (PBKDF2, 100,000 iterations) takes tens of milliseconds. If only the "account exists" path
/// paid that cost, an attacker could tell which emails are registered just by timing the responses, even though the
/// responses themselves are identical. The "no such account" paths call this to do the same work and throw it away.
/// </summary>
internal sealed class PasswordTimingEqualizer(IPasswordHasher<AppUser> hasher)
{
    private static readonly AppUser Nobody = new();

    // A real hash in the current format, made once per process, to verify against when there is no user.
    private static string? s_dummyHash;

    /// <summary>The cost of <c>CheckPasswordAsync</c> on a user that doesn't exist (login).</summary>
    public void VerifyAgainstDummy(string password)
    {
        string dummyHash = s_dummyHash ??= hasher.HashPassword(Nobody, Guid.NewGuid().ToString());
        _ = hasher.VerifyHashedPassword(Nobody, dummyHash, password);
    }

    /// <summary>The cost of hashing a new password (registration with an email that is already taken).</summary>
    public void HashAndDiscard(string password) => _ = hasher.HashPassword(Nobody, password);
}
