using System.Globalization;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Serilog.Events;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Persistence;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

// The "always on" half of continuous query optimization: slow SQL is logged (without parameter values) by every
// module's DbContext, and each query's TagWith("Feature.Name") reaches both the logs and pg_stat_statements.
public sealed class SlowCommandLoggingTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    private const string InterceptorSource = "TicketRush.BuildingBlocks.Persistence.SlowCommandInterceptor";
    private const string Tag = "Tests.SlowCommandLogging";

    // A value no SQL text, log template or setting contains: if it shows up in a log, a parameter value leaked.
    private const string ParameterValue = "leak-check-5f0c9e";

    private readonly PostgresFixture _postgres = postgres;

    [Fact]
    public async Task Query_with_threshold_zero_logs_one_slow_command_without_parameter_values()
    {
        await using TicketRushApiFactory factory = CreateFactory(Threshold(0));

        await RunTaggedQueryAsync(factory);

        LogEvent logged = SlowCommandEvents(factory).ShouldHaveSingleItem();
        logged.Level.ShouldBe(LogEventLevel.Warning);
        Scalar(logged, "QueryTag").ShouldBe(Tag);
        Scalar(logged, "CommandType").ShouldBe("ExecuteReader");
        Scalar(logged, "DbContext").ShouldBe("AuditDbContext");
        Scalar(logged, "ThresholdMs").ShouldBe("0");
        Scalar(logged, "CommandText").ShouldNotBeNull().ShouldContain("audit.audit_log");
        Scalar(logged, "CommandText").ShouldNotBeNull().ShouldContain("@"); // the placeholder is logged...

        // ...and the value is not, anywhere in the event.
        logged.RenderMessage(CultureInfo.InvariantCulture).ShouldNotContain(ParameterValue);
        foreach ((string name, LogEventPropertyValue value) in logged.Properties)
        {
            value.ToString().ShouldNotContain(ParameterValue, customMessage: $"property {name}");
        }
    }

    [Fact]
    public async Task Query_under_threshold_logs_nothing()
    {
        await using TicketRushApiFactory factory = CreateFactory(Threshold(60_000));

        await RunTaggedQueryAsync(factory);

        SlowCommandEvents(factory).ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveChanges_with_threshold_zero_logs_the_insert_without_its_values()
    {
        await using TicketRushApiFactory factory = CreateFactory(Threshold(0));

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IAuditLog>().WriteAsync(
                new AuditEntry("tests.slow_command", AuditOutcome.Success) { ActorId = ParameterValue },
                CancellationToken);
        }

        LogEvent logged = SlowCommandEvents(factory).ShouldHaveSingleItem();
        Scalar(logged, "CommandText").ShouldNotBeNull().ShouldContain("INSERT INTO audit.audit_log");
        Scalar(logged, "CommandType").ShouldBe("ExecuteReader"); // SaveChanges batches run as readers, even a single INSERT
        logged.RenderMessage(CultureInfo.InvariantCulture).ShouldNotContain(ParameterValue);
        logged.RenderMessage(CultureInfo.InvariantCulture).ShouldNotContain("tests.slow_command");
    }

    // "Every module context", including modules added later: each IModuleDatabase's DbContext as the Api builds it.
    [Fact]
    public async Task Every_module_DbContext_has_the_interceptor_and_no_sensitive_data_logging()
    {
        IModuleDatabase[] databases = [.. Factory.Services.GetServices<IModuleDatabase>()];
        databases.Select(d => d.Schema).ShouldBe(["audit", "identity", "catalog"], ignoreOrder: true);

        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        foreach (IModuleDatabase database in databases)
        {
            DbContext context = (DbContext)scope.ServiceProvider.GetRequiredService(database.ContextType);
            CoreOptionsExtension core = context.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()!;

            core.Interceptors!.Count(i => i.GetType().FullName == InterceptorSource)
                .ShouldBe(1, customMessage: database.Name);
            core.IsSensitiveDataLoggingEnabled.ShouldBeFalse(database.Name);
        }
    }

    [Fact]
    public async Task Tagged_query_shows_up_in_pg_stat_statements_with_its_tag_and_no_values()
    {
        // A query shape no other test runs. pg_stat_statements groups statements by their normalized SQL and ignores
        // comments, so the text it keeps (tag included) is the one it saw first.
        const string tag = "Tests.PgStatStatements";
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await AuditContext(scope).Database
                .SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM audit.audit_log WHERE target = {ParameterValue}")
                .TagWith(tag)
                .ToListAsync(CancellationToken);
        }

        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(_postgres.AdminConnectionString, CancellationToken);
        await using NpgsqlCommand command = new(
            "SELECT query FROM pg_stat_statements WHERE query LIKE '%' || @tag || '%' AND query LIKE '%target%'", connection);
        command.Parameters.AddWithValue("tag", tag);

        string query = (string)(await command.ExecuteScalarAsync(CancellationToken))!;
        query.ShouldStartWith($"-- {tag}");
        query.ShouldNotContain(ParameterValue);
    }

    private static Dictionary<string, string?> Threshold(int milliseconds) =>
        new() { [$"{DatabaseOptions.SectionName}:{nameof(DatabaseOptions.SlowCommandThresholdMs)}"] = milliseconds.ToString(CultureInfo.InvariantCulture) };

    private static async Task RunTaggedQueryAsync(TicketRushApiFactory factory)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();

        // An interpolated value in SqlQuery becomes a parameter (@p0), never part of the SQL text.
        await AuditContext(scope).Database
            .SqlQuery<string>($"SELECT actor_id AS \"Value\" FROM audit.audit_log WHERE actor_id = {ParameterValue}")
            .TagWith(Tag)
            .ToListAsync(CancellationToken);
    }

    // DbContexts are internal to their module; IModuleDatabase hands out the type.
    private static DbContext AuditContext(AsyncServiceScope scope)
    {
        IModuleDatabase audit = scope.ServiceProvider.GetServices<IModuleDatabase>().Single(d => d.Schema == "audit");
        return (DbContext)scope.ServiceProvider.GetRequiredService(audit.ContextType);
    }

    private static LogEvent[] SlowCommandEvents(TicketRushApiFactory factory) =>
        [.. factory.Logs.Events.Where(e => Scalar(e, "SourceContext") == InterceptorSource)];

    private static string? Scalar(LogEvent logEvent, string property) =>
        logEvent.Properties.TryGetValue(property, out LogEventPropertyValue? value) && value is ScalarValue scalar
            ? Convert.ToString(scalar.Value, CultureInfo.InvariantCulture)
            : null;
}
