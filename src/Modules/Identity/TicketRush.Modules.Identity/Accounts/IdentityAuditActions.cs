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

    /// <summary>The migrator made the configured account the first admin.</summary>
    public const string AdminBootstrapped = "identity.admin_bootstrapped";

    public static string UserTarget(Guid userId) => $"user:{userId:D}";
}
