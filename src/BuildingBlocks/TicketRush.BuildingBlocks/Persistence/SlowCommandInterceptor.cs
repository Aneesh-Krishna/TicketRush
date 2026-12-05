using System.Data.Common;

using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TicketRush.BuildingBlocks.Persistence;

/// <summary>
/// Logs every SQL command EF Core runs that takes at least <see cref="DatabaseOptions.SlowCommandThresholdMs"/>, as a
/// warning with the SQL text, the duration, the command type (reader, non-query, scalar), the DbContext and the query
/// tag (from <c>TagWith("Feature.Name")</c>). Serilog adds the trace id and correlation id, so a slow query in Seq
/// leads to its request and its trace. Registered on every module's DbContext by
/// <see cref="ModuleDbContextExtensions.AddModuleDbContext{TContext}"/>.
/// </summary>
/// <remarks>
/// Parameter values are never logged: only <see cref="DbCommand.CommandText"/>, which holds placeholders
/// (<c>@p0</c>, <c>@__email_0</c>), never values. Keep it that way: don't read <see cref="DbCommand.Parameters"/> here,
/// and don't turn on EnableSensitiveDataLogging (that would make EF Core's own logs print the values).
/// The duration is EF Core's "executed" time: until the first result is back, not until every row has been read.
/// It matches EF Core's own "Executed DbCommand (12ms)" line.
/// </remarks>
internal sealed partial class SlowCommandInterceptor(
    IOptionsMonitor<DatabaseOptions> options,
    ILogger<SlowCommandInterceptor> logger) : DbCommandInterceptor
{
    private const string TagPrefix = "-- ";

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        Inspect(command, eventData);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        Inspect(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        Inspect(command, eventData);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Inspect(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    {
        Inspect(command, eventData);
        return result;
    }

    public override ValueTask<object?> ScalarExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
    {
        Inspect(command, eventData);
        return ValueTask.FromResult(result);
    }

    /// <summary>The decision and the log line, apart from EF Core's event types so it can be unit tested.</summary>
    internal void LogIfSlow(string commandText, DbCommandMethod commandType, TimeSpan duration, string? dbContext)
    {
        int thresholdMs = options.CurrentValue.SlowCommandThresholdMs;
        if (duration < TimeSpan.FromMilliseconds(thresholdMs) || !logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        LogSlowCommand(
            logger,
            Math.Round(duration.TotalMilliseconds, 1),
            thresholdMs,
            commandType,
            dbContext ?? "unknown",
            ExtractTag(commandText),
            commandText);
    }

    /// <summary>
    /// The query's tag(s). EF Core writes each <c>TagWith</c> as <c>-- tag</c> lines before the SQL; several are
    /// joined with " | ". Null for SQL without tags (SaveChanges commands, untagged queries).
    /// </summary>
    internal static string? ExtractTag(string? commandText)
    {
        List<string>? tags = null;
        foreach (ReadOnlySpan<char> line in commandText.AsSpan().EnumerateLines())
        {
            if (!line.StartsWith(TagPrefix, StringComparison.Ordinal))
            {
                break;
            }

            ReadOnlySpan<char> tag = line[TagPrefix.Length..].Trim();
            if (!tag.IsEmpty)
            {
                (tags ??= []).Add(tag.ToString());
            }
        }

        return tags is null ? null : string.Join(" | ", tags);
    }

    private void Inspect(DbCommand command, CommandExecutedEventData eventData) =>
        LogIfSlow(command.CommandText, eventData.ExecuteMethod, eventData.Duration, eventData.Context?.GetType().Name);

    [LoggerMessage(
        EventName = "SlowDbCommand",
        Level = LogLevel.Warning,
        Message = "Slow database command: {ElapsedMs} ms (threshold {ThresholdMs} ms), {CommandType} on {DbContext}, tag {QueryTag}: {CommandText}")]
    private static partial void LogSlowCommand(
        ILogger logger, double elapsedMs, int thresholdMs, DbCommandMethod commandType, string dbContext, string? queryTag, string commandText);
}
