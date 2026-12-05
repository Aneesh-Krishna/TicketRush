using Microsoft.EntityFrameworkCore;

namespace TicketRush.BuildingBlocks.Auditing;

/// <summary>The audit log's own DbContext and schema. Migrations: Auditing/Migrations.</summary>
internal sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public const string Schema = "audit";
    public const string TableName = "audit_log";

    // Longest enum name (Success/Failure/Denied) with room to add more.
    private const int MaxOutcomeLength = 16;

    public DbSet<AuditLogRecord> Entries => Set<AuditLogRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<AuditLogRecord>(entry =>
        {
            entry.ToTable(TableName);
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Id).ValueGeneratedNever();
            entry.Property(e => e.Action).HasMaxLength(AuditEntry.MaxActionLength);
            entry.Property(e => e.ActorId).HasMaxLength(AuditEntry.MaxActorIdLength);
            entry.Property(e => e.Target).HasMaxLength(AuditEntry.MaxTargetLength);

            // As text, not a number: readable in psql and safe if the enum is ever reordered.
            entry.Property(e => e.Outcome).HasConversion<string>().HasMaxLength(MaxOutcomeLength);

            // The two questions an audit log gets asked: "what happened between X and Y" and "what did user Z do".
            entry.HasIndex(e => e.OccurredAt);
            entry.HasIndex(e => new { e.ActorId, e.OccurredAt });
        });
    }
}
