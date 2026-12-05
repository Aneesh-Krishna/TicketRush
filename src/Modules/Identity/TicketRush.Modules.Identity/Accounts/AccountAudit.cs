using System.Net;

using TicketRush.BuildingBlocks.Auditing;

namespace TicketRush.Modules.Identity.Accounts;

/// <summary>Writes account events to the audit log in one shape: user ids as actor/target, the caller's IP.</summary>
internal sealed class AccountAudit(IAuditLog auditLog)
{
    /// <param name="actor">The user who proved who they are (successful login or reset); null otherwise.</param>
    /// <param name="target">The account the event is about, when one exists.</param>
    public Task WriteAsync(string action, AuditOutcome outcome, Guid? actor, Guid? target, IPAddress? ipAddress, CancellationToken cancellationToken) =>
        auditLog.WriteAsync(
            new AuditEntry(action, outcome)
            {
                ActorId = actor?.ToString("D"),
                Target = target is { } userId ? IdentityAuditActions.UserTarget(userId) : null,
                IpAddress = ipAddress,
            },
            cancellationToken);
}
