using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MimeKit;

namespace TicketRush.BuildingBlocks.Email;

/// <summary>
/// The SMTP adapter for <see cref="IEmailSender"/>, built on MailKit. One connection per message: simple, and the
/// volume (account emails) is low. When volume grows, the outbox (Phase 3) batches sends in a background worker.
/// </summary>
internal sealed partial class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        EmailOptions settings = options.Value;

        using MimeMessage mime = BuildMessage(settings, message);
        using SmtpClient client = new() { Timeout = settings.TimeoutSeconds * 1000 };

        await client.ConnectAsync(settings.SmtpHost, settings.SmtpPort, ToMailKit(settings.Security), cancellationToken);
        if (!string.IsNullOrEmpty(settings.Username))
        {
            await client.AuthenticateAsync(settings.Username, settings.Password ?? "", cancellationToken);
        }

        // MailKit 5 sends a request object (message + optional envelope) instead of a bare MimeMessage.
        await client.SendAsync(new SendRequest(mime), cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);

        // The subject only: the recipient is personal data and the body may hold a token.
        LogSent(logger, message.Subject);
    }

    /// <summary>The MIME message, apart from the network part so it can be unit tested.</summary>
    internal static MimeMessage BuildMessage(EmailOptions settings, EmailMessage message)
    {
        MimeMessage mime = new();
        mime.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new TextPart("plain") { Text = message.TextBody };
        return mime;
    }

    internal static SecureSocketOptions ToMailKit(SmtpSecurity security) => security switch
    {
        SmtpSecurity.None => SecureSocketOptions.None,
        SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
        SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        _ => throw new ArgumentOutOfRangeException(nameof(security), security, "Unknown SMTP security mode."),
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent email \"{Subject}\"")]
    private static partial void LogSent(ILogger logger, string subject);
}
