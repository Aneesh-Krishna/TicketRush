using Microsoft.AspNetCore.Identity;

using TicketRush.BuildingBlocks.Results;

namespace TicketRush.Modules.Identity.Accounts;

internal static class AccountErrors
{
    /// <summary>
    /// The one login failure. Wrong password, unknown email, unconfirmed email and locked account all return exactly
    /// this, so the response never tells an attacker which emails have accounts or which accounts are locked.
    /// </summary>
    public static readonly Error InvalidCredentials =
        Error.Unauthorized("identity.invalid_credentials", "The email or password is incorrect.");

    /// <summary>Bad, expired or already-used link, or an unknown user id: the caller can't tell which.</summary>
    public static readonly Error InvalidToken =
        Error.Validation("identity.invalid_token", "This link is invalid or has expired. Request a new one.");

    public static Error WeakPassword(IdentityResult result) =>
        Error.Validation("identity.weak_password", string.Join(" ", result.Errors.Select(error => error.Description)));
}

/// <summary>Limits shared by the validators and the Identity options, so they can't drift apart.</summary>
internal static class AccountRules
{
    /// <summary>The database column is 256 (Identity's default).</summary>
    public const int MaxEmailLength = 256;

    /// <summary>
    /// NIST SP 800-63B: length is what makes a password strong, not forced symbols. 12 is above NIST's floor of 8
    /// and still easy to reach with a passphrase.
    /// </summary>
    public const int MinPasswordLength = 12;

    /// <summary>Long enough for any passphrase or password manager; short enough that hashing it can't be abused.</summary>
    public const int MaxPasswordLength = 128;

    /// <summary>Rejects "aaaaaaaaaaaa" and "abababababab".</summary>
    public const int MinUniquePasswordChars = 4;

    /// <summary>Data-protected tokens are a few hundred characters; anything far longer is not ours.</summary>
    public const int MaxTokenLength = 2048;
}
