using System.ComponentModel.DataAnnotations;

namespace TicketRush.BuildingBlocks.Persistence;

/// <summary>Settings shared by every module's DbContext. Section "Database".</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>
    /// A SQL command that takes at least this long (in milliseconds) is logged as a warning by
    /// <see cref="SlowCommandInterceptor"/>. 0 logs every command (useful in tests and when profiling).
    /// Read on every command, so a change in configuration applies without a restart.
    /// </summary>
    [Range(0, int.MaxValue)]
    public int SlowCommandThresholdMs { get; init; } = 200;
}
