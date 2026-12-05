namespace TicketRush.Modules.Identity.Accounts;

/// <summary>
/// The audit log's <c>Action</c> values for account events. Entries carry user ids (<c>user:{id}</c> as the target),
/// never email addresses or passwords.
/// </summary>
internal static class IdentityAuditActions
{
    /// <summary>
    /// Every login attempt. Success; Failure (wrong password or no such account); Denied (correct password but the
    /// email isn't confirmed, or the account is locked out).
    /// </summary>
    public const string Login = "identity.login";

    /// <summary>An account was locked after too many failed logins in a row. Outcome: Denied.</summary>
    public const string Lockout = "identity.lockout";

    /// <summary>
    /// A forgot-password request. Success when a reset email was sent; Failure when there is no confirmed account
    /// for the email (the caller still gets 202).
    /// </summary>
    public const string PasswordResetRequested = "identity.password_reset_requested";

    /// <summary>A password reset with a token. Success, or Failure (invalid/expired/used token, or a weak password).</summary>
    public const string PasswordReset = "identity.password_reset";

    /// <summary>
    /// A refresh-token exchange. Success; Failure (unknown, malformed or expired token). Reuse is audited separately.
    /// </summary>
    public const string TokenRefresh = "identity.token_refresh";

    /// <summary>
    /// A consumed or revoked refresh token was presented again (or lost a race to the same token), so its whole family
    /// was revoked. Outcome: Denied. A sign that a token was stolen: alert on it.
    /// </summary>
    public const string RefreshTokenReuse = "identity.refresh_token_reuse";

    /// <summary>A logout revoked a refresh-token family. Success only (an unknown token changes nothing).</summary>
    public const string Logout = "identity.logout";

    /// <summary>A signed-in password change. Success (every session revoked), or Failure (wrong or weak password).</summary>
    public const string PasswordChange = "identity.password_change";

    /// <summary>
    /// A sign-in code request. Success when a code was emailed; Failure when there is no confirmed account for the
    /// email; Denied when the email is over its request limit. The caller gets 202 in every case.
    /// </summary>
    public const string OtpRequested = "identity.otp_requested";

    /// <summary>
    /// A sign-in with a code. Success; Failure (no account, no code, wrong, expired, used or superseded code);
    /// Denied (the code is out of attempts, the account is locked out, or the email is over its verify limit).
    /// </summary>
    public const string OtpLogin = "identity.otp_login";

    /// <summary>The migrator made the configured account the first admin.</summary>
    public const string AdminBootstrapped = "identity.admin_bootstrapped";

    public static string UserTarget(Guid userId) => $"user:{userId:D}";
}
