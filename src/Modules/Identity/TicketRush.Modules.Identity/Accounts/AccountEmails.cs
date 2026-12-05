using Microsoft.Extensions.Options;

using TicketRush.BuildingBlocks.Email;

namespace TicketRush.Modules.Identity.Accounts;

/// <summary>
/// The text of every account email. Links point at the web app (<see cref="AccountLinkOptions.AppBaseUrl"/>), carry
/// the user id and the Base64Url-encoded token, and never the email address (URLs end up in logs and browser history).
/// </summary>
internal sealed class AccountEmails(IOptions<AccountLinkOptions> links)
{
    public const string ConfirmEmailSubject = "Confirm your TicketRush email";
    public const string AlreadyRegisteredSubject = "You already have a TicketRush account";
    public const string ResetPasswordSubject = "Reset your TicketRush password";
    public const string SignInCodeSubject = "Your TicketRush sign-in code";

    public EmailMessage ConfirmEmail(string to, Guid userId, string encodedToken) => new(
        to,
        ConfirmEmailSubject,
        $"""
        Welcome to TicketRush!

        Confirm your email address to finish creating your account:
        {Link("confirm-email", userId, encodedToken)}

        If you didn't sign up, ignore this email.
        """);

    /// <summary>
    /// Sent instead of an error when someone registers with an email that already has an account. The owner learns
    /// about it; the person who submitted the form learns nothing (they get the same 202 as a new registration).
    /// </summary>
    public EmailMessage AlreadyRegistered(string to) => new(
        to,
        AlreadyRegisteredSubject,
        $"""
        Someone tried to create a TicketRush account with this email address, but you already have one.

        If it was you, sign in instead. Forgot your password? Reset it here:
        {BaseUrl()}/forgot-password

        If it wasn't you, you can ignore this email: your account has not changed.
        """);

    public EmailMessage ResetPassword(string to, Guid userId, string encodedToken) => new(
        to,
        ResetPasswordSubject,
        $"""
        We received a request to reset your TicketRush password.

        Choose a new password here (the link works once):
        {Link("reset-password", userId, encodedToken)}

        If you didn't ask for this, ignore this email: your password has not changed.
        """);

    /// <summary>
    /// The code only, no link: a link would be opened by mail scanners and previewers, and the point of a code is
    /// that the person types it into the app where they started signing in.
    /// </summary>
    public static EmailMessage SignInCode(string to, string code) => new(
        to,
        SignInCodeSubject,
        $"""
        Your TicketRush sign-in code is:

        {code}

        It works once, for 5 minutes. Never share it: TicketRush will never ask you for it.

        If you didn't try to sign in, ignore this email: nobody can sign in without the code.
        """);

    private string BaseUrl() => links.Value.AppBaseUrl!.ToString().TrimEnd('/');

    // The token is Base64Url, already URL-safe; the id is a Guid. Nothing here needs escaping.
    private string Link(string page, Guid userId, string encodedToken) =>
        $"{BaseUrl()}/{page}?userId={userId:D}&token={encodedToken}";
}
