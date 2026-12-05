namespace TicketRush.BuildingBlocks.Auditing;

internal sealed class EfAuditLog(AuditDbContext dbContext, TimeProvider timeProvider) : IAuditLog
{
    public async Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        Validate(entry);

        DateTimeOffset now = timeProvider.GetUtcNow();
        dbContext.Entries.Add(new AuditLogRecord
        {
            Id = Guid.CreateVersion7(now),
            OccurredAt = now,
            ActorId = entry.ActorId,
            Action = entry.Action,
            Target = entry.Target,
            Outcome = entry.Outcome,
            IpAddress = entry.IpAddress,
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    // Callers are our own code, so a bad entry is a bug: fail loudly rather than store a truncated record.
    internal static void Validate(AuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Action, nameof(entry.Action));

        RequireMaxLength(entry.Action, AuditEntry.MaxActionLength, nameof(entry.Action));
        RequireMaxLength(entry.ActorId, AuditEntry.MaxActorIdLength, nameof(entry.ActorId));
        RequireMaxLength(entry.Target, AuditEntry.MaxTargetLength, nameof(entry.Target));

        if (!Enum.IsDefined(entry.Outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(entry), entry.Outcome, "Unknown audit outcome.");
        }
    }

    private static void RequireMaxLength(string? value, int maxLength, string name)
    {
        if (value is not null && value.Length > maxLength)
        {
            throw new ArgumentException($"{name} is longer than {maxLength} characters.", name);
        }
    }
}
