using System.Security.Cryptography;

using Microsoft.AspNetCore.WebUtilities;

namespace TicketRush.Modules.Identity.Tokens;

/// <summary>
/// The refresh token the client holds: 32 bytes from the OS's cryptographic RNG, sent as Base64Url (43 characters).
/// The database keeps only <see cref="Hash"/> of those bytes.
/// <para>
/// <b>Why plain SHA-256 is enough here, when it is wrong for passwords.</b> Hashing protects a stored secret only
/// if the attacker can't just try every possible input. A password comes from a small, guessable space, so a fast
/// hash lets a GPU test billions of guesses a second: passwords need a deliberately slow, salted hash (Identity's
/// PBKDF2). These tokens are 256 random bits: 2^256 possibilities, with no dictionary to start from, so even a fast
/// hash can't be reversed, and salting adds nothing (no two tokens are equal, and no precomputed table can cover
/// the space). A fast hash also keeps <c>/refresh</c> cheap and lets the lookup use a unique index on the hash.
/// </para>
/// </summary>
internal static class RefreshTokenSecret
{
    public const int ByteLength = 32;

    /// <summary>Longest Base64Url string we accept; 32 bytes encode to 43 characters.</summary>
    public const int MaxEncodedLength = 64;

    /// <summary>A new token: the string for the client and the hash for the database.</summary>
    public static (string Token, byte[] Hash) Create()
    {
        byte[] secret = RandomNumberGenerator.GetBytes(ByteLength);
        return (WebEncoders.Base64UrlEncode(secret), SHA256.HashData(secret));
    }

    /// <summary>The hash to look up, or null if <paramref name="token"/> can't be one of ours (wrong shape or size).</summary>
    public static byte[]? TryHash(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MaxEncodedLength)
        {
            return null;
        }

        try
        {
            byte[] secret = WebEncoders.Base64UrlDecode(token);
            return secret.Length == ByteLength ? SHA256.HashData(secret) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
