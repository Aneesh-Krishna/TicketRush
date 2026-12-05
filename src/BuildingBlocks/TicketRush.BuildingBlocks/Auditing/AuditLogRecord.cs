using System.Net;

namespace TicketRush.BuildingBlocks.Auditing;

/// <summary>A row of <c>audit.audit_log</c>. Only <see cref="EfAuditLog"/> creates these; nothing updates them.</summary>
internal sealed class AuditLogRecord
{
    /// <summary>UUIDv7 from the entry's time, so IDs sort in the order entries were written.</summary>
    public Guid Id { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    public string? ActorId { get; init; }

    public required string Action { get; init; }

    public string? Target { get; init; }

    public AuditOutcome Outcome { get; init; }

    /// <summary>Stored as Postgres <c>inet</c>.</summary>
    public IPAddress? IpAddress { get; init; }
}
