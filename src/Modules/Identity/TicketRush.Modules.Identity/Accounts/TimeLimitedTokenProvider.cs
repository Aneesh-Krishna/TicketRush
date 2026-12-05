using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

using TicketRush.Modules.Identity.Data;

namespace TicketRush.Modules.Identity.Accounts;

/// <summary>
/// Single-use, expiring tokens for account emails. The same design as Identity's DataProtectorTokenProvider (which
/// AddDefaultTokenProviders registers), but on the app's <see cref="TimeProvider"/>: the stock provider reads
/// <c>DateTimeOffset.UtcNow</c>, so expiry could not be tested without sleeping.
/// <para>
/// The token is the creation time, user id, purpose and security stamp, encrypted and signed with ASP.NET Core Data
/// Protection (so it can't be read or forged). It is valid only if it decrypts, is younger than <see cref="Lifetime"/>,
/// and its user id, purpose and security stamp still match. <b>Single use</b> comes from the security stamp:
/// resetting the password changes the stamp, which invalidates every token issued before it.
/// </para>
/// </summary>
internal abstract class TimeLimitedTokenProvider(IDataProtectionProvider dataProtection, TimeProvider timeProvider, string name)
    : IUserTwoFactorTokenProvider<AppUser>
{
    // One protector per provider: a reset token can't be replayed as a confirmation token even before the purpose check.
    private readonly IDataProtector _protector = dataProtection.CreateProtector("TicketRush.Identity.Tokens", name);

    protected abstract TimeSpan Lifetime { get; }

    /// <summary>These tokens go in emails, not 2FA prompts.</summary>
    public Task<bool> CanGenerateTwoFactorTokenAsync(UserManager<AppUser> manager, AppUser user) => Task.FromResult(false);

    public async Task<string> GenerateAsync(string purpose, UserManager<AppUser> manager, AppUser user)
    {
        ArgumentNullException.ThrowIfNull(manager);

        using MemoryStream buffer = new();
        using (BinaryWriter writer = new(buffer, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(timeProvider.GetUtcNow().UtcTicks);
            writer.Write(await manager.GetUserIdAsync(user));
            writer.Write(purpose);
            writer.Write(await manager.GetSecurityStampAsync(user) ?? "");
        }

        return Convert.ToBase64String(_protector.Protect(buffer.ToArray()));
    }

    public async Task<bool> ValidateAsync(string purpose, string token, UserManager<AppUser> manager, AppUser user)
    {
        ArgumentNullException.ThrowIfNull(manager);

        if (!TryRead(token, out DateTimeOffset createdAt, out string userId, out string tokenPurpose, out string stamp))
        {
            return false;
        }

        if (createdAt + Lifetime < timeProvider.GetUtcNow())
        {
            return false; // expired
        }

        string expectedStamp = await manager.GetSecurityStampAsync(user) ?? "";
        return userId == await manager.GetUserIdAsync(user)
            && tokenPurpose == purpose
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(stamp), Encoding.UTF8.GetBytes(expectedStamp));
    }

    // Anything that isn't a token we issued (bad base64, wrong key, tampered, truncated) is just "invalid".
    private bool TryRead(string token, out DateTimeOffset createdAt, out string userId, out string purpose, out string stamp)
    {
        (createdAt, userId, purpose, stamp) = (default, "", "", "");
        try
        {
            using MemoryStream buffer = new(_protector.Unprotect(Convert.FromBase64String(token)));
            using BinaryReader reader = new(buffer, Encoding.UTF8);
            createdAt = new DateTimeOffset(reader.ReadInt64(), TimeSpan.Zero);
            userId = reader.ReadString();
            purpose = reader.ReadString();
            stamp = reader.ReadString();
            return buffer.Position == buffer.Length;
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or EndOfStreamException or ArgumentException)
        {
            return false;
        }
    }
}

/// <summary>Email confirmation links. Lifetime: <see cref="TokenLifetimeOptions.EmailConfirmation"/>.</summary>
internal sealed class EmailConfirmationTokenProvider(
    IDataProtectionProvider dataProtection, TimeProvider timeProvider, IOptions<TokenLifetimeOptions> lifetimes)
    : TimeLimitedTokenProvider(dataProtection, timeProvider, Name)
{
    public const string Name = "TicketRush.EmailConfirmation";

    protected override TimeSpan Lifetime => lifetimes.Value.EmailConfirmation;
}

/// <summary>Password reset links. Lifetime: <see cref="TokenLifetimeOptions.PasswordReset"/>.</summary>
internal sealed class PasswordResetTokenProvider(
    IDataProtectionProvider dataProtection, TimeProvider timeProvider, IOptions<TokenLifetimeOptions> lifetimes)
    : TimeLimitedTokenProvider(dataProtection, timeProvider, Name)
{
    public const string Name = "TicketRush.PasswordReset";

    protected override TimeSpan Lifetime => lifetimes.Value.PasswordReset;
}
