using System.Net;

namespace TicketRush.BuildingBlocks.Auditing;

/// <summary>
/// What happened (<see cref="Action"/>), how it ended (<see cref="Outcome"/>), who did it, to what, and from where.
/// The time is added by <see cref="IAuditLog"/> from the app's TimeProvider.
/// </summary>
/// <remarks>
/// Never put secrets or full personal data here (passwords, tokens, card numbers, full emails): the log is
/// kept for a long time and can't be edited. Use IDs: a user ID as <see cref="ActorId"/>, an order ID as <see cref="Target"/>.
/// </remarks>
/// <param name="Action">Dotted name of the event, for example <c>identity.login</c> or <c>booking.refund</c>.</param>
/// <param name="Outcome">Whether it succeeded, failed, or was refused.</param>
public sealed record AuditEntry(string Action, AuditOutcome Outcome)
{
    public const int MaxActionLength = 100;
    public const int MaxActorIdLength = 100;
    public const int MaxTargetLength = 200;

    /// <summary>Who: the user's ID, or null when nobody is signed in (for example a failed login).</summary>
    public string? ActorId { get; init; }

    /// <summary>What it was done to, for example <c>order:0193...</c>. Optional.</summary>
    public string? Target { get; init; }

    /// <summary>Where from: the client's IP (from forwarded headers once Nginx is in front). Optional.</summary>
    public IPAddress? IpAddress { get; init; }
}

public enum AuditOutcome
{
    Success,
    Failure,

    /// <summary>Refused by authorization, a rate limit or a business rule.</summary>
    Denied,
}
