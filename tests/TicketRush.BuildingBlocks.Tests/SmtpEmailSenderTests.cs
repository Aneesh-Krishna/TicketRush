using MailKit.Security;

using MimeKit;

using TicketRush.BuildingBlocks.Email;

namespace TicketRush.BuildingBlocks.Tests;

// The message and the TLS mode, without a network: sending itself is MailKit's job (and Mailpit's, locally).
public sealed class SmtpEmailSenderTests
{
    private static readonly EmailOptions Settings = new()
    {
        SmtpHost = "smtp.example.com",
        FromAddress = "no-reply@ticketrush.test",
        FromName = "TicketRush",
    };

    [Fact]
    public void BuildMessage_sets_from_to_subject_and_plain_text_body()
    {
        using MimeMessage mime = SmtpEmailSender.BuildMessage(Settings, new EmailMessage("ada@example.com", "Hello", "Body text"));

        mime.From.Mailboxes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            from => from.Address.ShouldBe("no-reply@ticketrush.test"),
            from => from.Name.ShouldBe("TicketRush"));
        mime.To.Mailboxes.ShouldHaveSingleItem().Address.ShouldBe("ada@example.com");
        mime.Subject.ShouldBe("Hello");
        mime.TextBody.ShouldBe("Body text");
        mime.HtmlBody.ShouldBeNull();
    }

    [Fact]
    public void BuildMessage_with_an_invalid_recipient_throws()
    {
        Should.Throw<ParseException>(() => SmtpEmailSender.BuildMessage(Settings, new EmailMessage("not an address", "Hello", "Body")));
    }

    [Theory]
    [InlineData(SmtpSecurity.None, SecureSocketOptions.None)]
    [InlineData(SmtpSecurity.StartTls, SecureSocketOptions.StartTls)]
    [InlineData(SmtpSecurity.SslOnConnect, SecureSocketOptions.SslOnConnect)]
    public void ToMailKit_maps_every_security_mode(SmtpSecurity security, SecureSocketOptions expected)
    {
        SmtpEmailSender.ToMailKit(security).ShouldBe(expected);
    }

    [Fact]
    public void ToMailKit_unknown_mode_throws()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => SmtpEmailSender.ToMailKit((SmtpSecurity)99));
    }

    [Fact]
    public void Default_security_is_StartTls_so_mail_is_never_sent_in_clear_text_by_accident()
    {
        new EmailOptions().Security.ShouldBe(SmtpSecurity.StartTls);
    }
}
