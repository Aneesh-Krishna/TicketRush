namespace TicketRush.BuildingBlocks.Email;

/// <summary>
/// Port for sending an email. Modules depend on this interface, never on SMTP or MailKit: the Api plugs in
/// <see cref="SmtpEmailSender"/> (Mailpit locally, a real SMTP relay in production), the tests plug in an in-memory
/// fake, and Phase 3 can swap in an outbox-backed sender without touching a single handler.
/// </summary>
/// <remarks>
/// Not to be confused with <c>Microsoft.AspNetCore.Identity.IEmailSender&lt;TUser&gt;</c>, which only exists for
/// MapIdentityApi (not used here, see ADR-0007).
/// </remarks>
public interface IEmailSender
{
    /// <summary>Sends one message. Throws if the message could not be handed to the mail server.</summary>
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>A plain-text email to one recipient.</summary>
/// <param name="To">The recipient's address.</param>
/// <param name="Subject">One line, no user input in it (MailKit encodes it, but keep subjects constant anyway).</param>
/// <param name="TextBody">The body. May contain links with tokens, so never log it.</param>
public sealed record EmailMessage(string To, string Subject, string TextBody);
