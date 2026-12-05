using System.ComponentModel.DataAnnotations;

namespace TicketRush.BuildingBlocks.Email;

/// <summary>
/// How <see cref="SmtpEmailSender"/> reaches the mail server (section "Email"). Locally the AppHost points it at the
/// Mailpit container; in production at the SMTP relay. The password comes from user secrets or a secret store,
/// never from appsettings.json.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    [Required]
    public string SmtpHost { get; init; } = "";

    [Range(1, 65535)]
    public int SmtpPort { get; init; } = 587;

    /// <summary>
    /// TLS mode. StartTls by default, so a missing setting never sends mail in clear text. Only Mailpit
    /// (a local container that never leaves the machine) runs with None.
    /// </summary>
    public SmtpSecurity Security { get; init; } = SmtpSecurity.StartTls;

    [Required]
    [EmailAddress]
    public string FromAddress { get; init; } = "";

    [Required]
    [MaxLength(100)]
    public string FromName { get; init; } = "TicketRush";

    /// <summary>Optional. When set, the sender authenticates with it and <see cref="Password"/>.</summary>
    public string? Username { get; init; }

    public string? Password { get; init; }

    /// <summary>Connect/send timeout, so a hung mail server can't hold a request thread for minutes.</summary>
    [Range(1, 300)]
    public int TimeoutSeconds { get; init; } = 30;
}

public enum SmtpSecurity
{
    /// <summary>Plain text. For a local Mailpit container only.</summary>
    None,

    /// <summary>Connect in plain text, then upgrade with STARTTLS (port 587). Fails if the server can't.</summary>
    StartTls,

    /// <summary>TLS from the first byte (port 465).</summary>
    SslOnConnect,
}
