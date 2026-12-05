using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TicketRush.Modules.Identity.Otp;

/// <summary>
/// Makes sign-in codes and the hashes stored for them.
/// <para>
/// <b>Why HMAC with a pepper, when refresh tokens get plain SHA-256.</b> A refresh token is 256 random bits: nobody
/// can try them all. A 6-digit code has only 10^6 values: with a plain SHA-256 in a stolen table, an attacker hashes
/// all million codes in well under a second and reads every live code off the table. HMAC-SHA256 keyed with a secret
/// pepper that lives in configuration, not in the database, makes that table useless on its own: without the key there
/// is nothing to compare against. (A slow hash wouldn't help: a million guesses is too few for any work factor that
/// still lets the server check a code quickly.)
/// </para>
/// </summary>
internal sealed class OtpCodeHasher(byte[] pepper)
{
    private readonly byte[] _pepper = pepper is { Length: >= OtpOptions.MinPepperBytes }
        ? (byte[])pepper.Clone()
        : throw new ArgumentException($"The pepper must be at least {OtpOptions.MinPepperBytes} bytes.", nameof(pepper));

    /// <summary>
    /// A uniformly random code from the OS's cryptographic RNG, zero-padded: 000042 is as likely as 913574.
    /// (GetInt32 avoids modulo bias; Random would be predictable.)
    /// </summary>
    public static string NewCode() =>
        RandomNumberGenerator.GetInt32(0, OtpRules.CodeSpace).ToString("D6", CultureInfo.InvariantCulture);

    public byte[] Hash(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return HMACSHA256.HashData(_pepper, Encoding.ASCII.GetBytes(code));
    }

    /// <summary>
    /// Constant-time comparison: how long it takes doesn't depend on how many leading bytes match, so response
    /// times leak nothing about the stored hash.
    /// </summary>
    public bool Matches(string code, byte[] storedHash)
    {
        ArgumentNullException.ThrowIfNull(storedHash);
        return CryptographicOperations.FixedTimeEquals(Hash(code), storedHash);
    }
}
