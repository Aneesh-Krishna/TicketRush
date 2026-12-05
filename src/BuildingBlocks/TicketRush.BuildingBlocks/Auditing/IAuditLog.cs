namespace TicketRush.BuildingBlocks.Auditing;

/// <summary>
/// Append-only log of security-relevant events (login, failed login, password change, role change, refund,
/// admin actions). Stored in <c>audit.audit_log</c>; the app's database role may only INSERT and SELECT
/// there, so nothing the app does (a bug, or an attacker inside it) can edit or delete an entry.
/// </summary>
public interface IAuditLog
{
    /// <summary>
    /// Writes one entry, stamped with the current time, and saves it immediately (its own transaction, separate
    /// from the caller's DbContext). Throws <see cref="ArgumentException"/> if a field is missing or too long.
    /// </summary>
    Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken);
}
