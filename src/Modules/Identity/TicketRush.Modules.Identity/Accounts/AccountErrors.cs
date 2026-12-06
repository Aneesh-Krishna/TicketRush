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

    /// <summary>
    /// The one refresh failure: unknown, malformed, expired, consumed (reuse) and revoked tokens all return this, so
    /// a caller learns nothing about which tokens exist.
    /// </summary>
    public static readonly Error InvalidRefreshToken =
        Error.Unauthorized("identity.invalid_refresh_token", "The refresh token is invalid or has expired. Sign in again.");

    /// <summary>Change password: the current password is wrong.</summary>
    public static readonly Error InvalidCurrentPassword =
        Error.Validation("identity.invalid_current_password", "The current password is incorrect.");

    /// <summary>The access token is valid but its user no longer exists.</summary>
    public static readonly Error UnknownUser =
        Error.Unauthorized("identity.unknown_user", "Sign in again.");

    /// <summary>
    /// The one OTP sign-in failure: no such account, no code, wrong code, expired, already used, superseded, out of
    /// attempts or locked account all return this, so a caller learns nothing about which emails have accounts.
    /// </summary>
    public static readonly Error InvalidOtp =
        Error.Unauthorized("identity.invalid_otp", "The code is invalid or has expired. Request a new one.");

    /// <summary>Too many OTP verifications for one email in the current window.</summary>
    public static readonly Error OtpRateLimited =
        Error.TooManyRequests("identity.otp_rate_limited", "Too many attempts. Wait a few minutes, then request a new code.");

    /// <summary>The returnUrl of a Google sign-in or link is not on Identity:Google:AllowedReturnUrls.</summary>
    public static readonly Error InvalidReturnUrl =
        Error.Validation("identity.invalid_return_url", "The return URL is not allowed.");

    /// <summary>The callback ran without a valid External cookie (expired after 5 minutes, or opened directly).</summary>
    public static readonly Error ExternalSignInExpired =
        Error.Validation("identity.external_sign_in_expired", "The Google sign-in expired or was not started here. Start again.");

    /// <summary>The one exchange failure: unknown, malformed, expired and used codes all return this.</summary>
    public static readonly Error InvalidExchangeCode =
        Error.Unauthorized("identity.invalid_exchange_code", "The sign-in code is invalid or has expired. Sign in again.");

    /// <summary>Unlink: the user has no login with this provider.</summary>
    public static readonly Error ExternalLoginNotFound =
        Error.NotFound("identity.external_login_not_found", "No Google account is linked.");

    /// <summary>Unlink: removing this login would leave the account with no way to sign in.</summary>
    public static readonly Error LastSignInMethod =
        Error.Conflict("identity.last_sign_in_method", "This is your only way to sign in. Set a password first.");

    /// <summary>Set password: the account already has one (use change-password).</summary>
    public static readonly Error PasswordAlreadySet =
        Error.Conflict("identity.password_already_set", "This account already has a password. Use change-password instead.");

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
