using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using TicketRush.BuildingBlocks.Persistence;

namespace TicketRush.BuildingBlocks.Tests;

public sealed class SlowCommandInterceptorTests
{
    private const string Sql = "SELECT a.id FROM audit.audit_log AS a WHERE a.actor_id = @__actorId_0";

    private readonly CapturingLogger _logger = new();
    private readonly TestOptionsMonitor _options = new(new DatabaseOptions { SlowCommandThresholdMs = 200 });

    [Theory]
    [InlineData(200)]   // exactly at the threshold
    [InlineData(201)]
    [InlineData(5000)]
    public void LogIfSlow_at_or_over_threshold_logs_one_warning(int durationMs)
    {
        CreateInterceptor().LogIfSlow(Sql, DbCommandMethod.ExecuteReader, TimeSpan.FromMilliseconds(durationMs), "AuditDbContext");

        CapturedLog entry = _logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.EventName.ShouldBe("SlowDbCommand");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(199.9)]
    public void LogIfSlow_under_threshold_logs_nothing(double durationMs)
    {
        CreateInterceptor().LogIfSlow(Sql, DbCommandMethod.ExecuteReader, TimeSpan.FromMilliseconds(durationMs), "AuditDbContext");

        _logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void LogIfSlow_threshold_zero_logs_even_an_instant_command()
    {
        _options.Value = new DatabaseOptions { SlowCommandThresholdMs = 0 };

        CreateInterceptor().LogIfSlow(Sql, DbCommandMethod.ExecuteNonQuery, TimeSpan.Zero, "AuditDbContext");

        _logger.Entries.ShouldHaveSingleItem();
    }

    [Fact]
    public void LogIfSlow_reads_the_threshold_on_every_command()
    {
        SlowCommandInterceptor interceptor = CreateInterceptor();

        interceptor.LogIfSlow(Sql, DbCommandMethod.ExecuteReader, TimeSpan.FromMilliseconds(100), "AuditDbContext");
        _options.Value = new DatabaseOptions { SlowCommandThresholdMs = 50 };
        interceptor.LogIfSlow(Sql, DbCommandMethod.ExecuteReader, TimeSpan.FromMilliseconds(100), "AuditDbContext");

        _logger.Entries.ShouldHaveSingleItem();
    }

    [Fact]
    public void LogIfSlow_logs_sql_duration_command_type_context_and_tag()
    {
        const string taggedSql = "-- Catalog.GetEvent\n\n" + Sql;

        CreateInterceptor().LogIfSlow(taggedSql, DbCommandMethod.ExecuteScalar, TimeSpan.FromMilliseconds(250.04), "CatalogDbContext");

        IReadOnlyDictionary<string, object?> properties = _logger.Entries.ShouldHaveSingleItem().Properties;
        properties["CommandText"].ShouldBe(taggedSql);
        properties["ElapsedMs"].ShouldBe(250.0);
        properties["ThresholdMs"].ShouldBe(200);
        properties["CommandType"].ShouldBe(DbCommandMethod.ExecuteScalar);
        properties["DbContext"].ShouldBe("CatalogDbContext");
        properties["QueryTag"].ShouldBe("Catalog.GetEvent");
    }

    [Fact]
    public void LogIfSlow_without_context_logs_unknown()
    {
        CreateInterceptor().LogIfSlow(Sql, DbCommandMethod.ExecuteReader, TimeSpan.FromSeconds(1), dbContext: null);

        _logger.Entries.ShouldHaveSingleItem().Properties["DbContext"].ShouldBe("unknown");
    }

    [Fact]
    public void LogIfSlow_logs_nothing_when_warnings_are_disabled()
    {
        _logger.Enabled = false;

        CreateInterceptor().LogIfSlow(Sql, DbCommandMethod.ExecuteReader, TimeSpan.FromSeconds(1), "AuditDbContext");

        _logger.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(Sql)]
    [InlineData("SELECT 1 -- Catalog.GetEvent")]            // a comment after the SQL is not a tag
    [InlineData("SELECT 1\n-- Catalog.GetEvent")]
    [InlineData("--\n\nSELECT 1")]                           // a bare "--" is not a tag either
    public void ExtractTag_without_leading_tag_returns_null(string? commandText)
    {
        SlowCommandInterceptor.ExtractTag(commandText).ShouldBeNull();
    }

    [Theory]
    [InlineData("-- Catalog.GetEvent\n\nSELECT 1", "Catalog.GetEvent")]
    [InlineData("-- Catalog.GetEvent\r\n\r\nSELECT 1", "Catalog.GetEvent")]       // Windows line endings
    [InlineData("-- Catalog.GetEvent", "Catalog.GetEvent")]                       // tag only
    [InlineData("-- Catalog.GetEvent  \n\nSELECT 1", "Catalog.GetEvent")]         // trailing spaces trimmed
    [InlineData("-- Catalog.GetEvent\n-- Booking.Hold\n\nSELECT 1", "Catalog.GetEvent | Booking.Hold")]
    public void ExtractTag_returns_the_leading_tags(string commandText, string expected)
    {
        SlowCommandInterceptor.ExtractTag(commandText).ShouldBe(expected);
    }

    private SlowCommandInterceptor CreateInterceptor() => new(_options, _logger);

    private sealed record CapturedLog(LogLevel Level, string? EventName, IReadOnlyDictionary<string, object?> Properties);

    private sealed class CapturingLogger : ILogger<SlowCommandInterceptor>
    {
        public List<CapturedLog> Entries { get; } = [];

        public bool Enabled { get; set; } = true;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => Enabled;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // [LoggerMessage] state is the list of named template values (plus "{OriginalFormat}").
            Dictionary<string, object?> properties = state is IEnumerable<KeyValuePair<string, object?>> values
                ? values.ToDictionary(pair => pair.Key, pair => pair.Value)
                : [];
            Entries.Add(new CapturedLog(logLevel, eventId.Name, properties));
        }
    }

    private sealed class TestOptionsMonitor(DatabaseOptions value) : IOptionsMonitor<DatabaseOptions>
    {
        public DatabaseOptions Value { get; set; } = value;

        public DatabaseOptions CurrentValue => Value;

        public DatabaseOptions Get(string? name) => Value;

        public IDisposable? OnChange(Action<DatabaseOptions, string?> listener) => null;
    }
}
