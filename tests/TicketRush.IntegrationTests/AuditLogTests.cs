using System.Net;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

// IAuditLog as the Api runs it (role ticketrush_app), and the permissions that make the log append-only.
public sealed class AuditLogTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    private readonly PostgresFixture _postgres = postgres;

    private static readonly AuditEntry Login = new("identity.login", AuditOutcome.Success)
    {
        ActorId = "user-1",
        Target = "session:abc",
        IpAddress = IPAddress.Parse("203.0.113.7"),
    };

    [Fact]
    public async Task WriteAsync_stores_the_entry_with_the_current_time()
    {
        Time.Advance(TimeSpan.FromMinutes(5));

        await WriteAsync(Login);

        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(_postgres.ConnectionString, CancellationToken);
        await using NpgsqlCommand command = new(
            "SELECT id, occurred_at, actor_id, action, target, outcome, ip_address FROM audit.audit_log", connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(CancellationToken);

        (await reader.ReadAsync(CancellationToken)).ShouldBeTrue();
        reader.GetGuid(0).Version.ShouldBe(7);
        reader.GetFieldValue<DateTimeOffset>(1).ShouldBe(TicketRushApiFactory.StartTime.AddMinutes(5));
        reader.GetString(2).ShouldBe("user-1");
        reader.GetString(3).ShouldBe("identity.login");
        reader.GetString(4).ShouldBe("session:abc");
        reader.GetString(5).ShouldBe("Success");
        reader.GetFieldValue<IPAddress>(6).ShouldBe(IPAddress.Parse("203.0.113.7"));
        (await reader.ReadAsync(CancellationToken)).ShouldBeFalse();
    }

    [Fact]
    public async Task WriteAsync_without_optional_fields_stores_nulls()
    {
        await WriteAsync(new AuditEntry("identity.login_failed", AuditOutcome.Failure));

        long count = await CountAsync("actor_id IS NULL AND target IS NULL AND ip_address IS NULL AND outcome = 'Failure'");
        count.ShouldBe(1);
    }

    [Fact]
    public async Task WriteAsync_twice_stores_two_entries()
    {
        await WriteAsync(Login);
        await WriteAsync(Login);

        (await CountAsync("TRUE")).ShouldBe(2);
    }

    [Fact]
    public async Task WriteAsync_invalid_entry_throws_and_stores_nothing()
    {
        await Should.ThrowAsync<ArgumentException>(() => WriteAsync(Login with { Action = "" }));

        (await CountAsync("TRUE")).ShouldBe(0);
    }

    [Fact]
    public async Task App_role_cannot_update_audit_rows()
    {
        await WriteAsync(Login);

        PostgresException error = await AppRoleFailsAsync("UPDATE audit.audit_log SET outcome = 'Failure'");

        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
        (await CountAsync("outcome = 'Success'")).ShouldBe(1);
    }

    [Fact]
    public async Task App_role_cannot_delete_audit_rows()
    {
        await WriteAsync(Login);

        PostgresException error = await AppRoleFailsAsync("DELETE FROM audit.audit_log");

        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
        (await CountAsync("TRUE")).ShouldBe(1);
    }

    [Fact]
    public async Task App_role_cannot_truncate_audit_log()
    {
        await WriteAsync(Login);

        PostgresException error = await AppRoleFailsAsync("TRUNCATE audit.audit_log");

        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
        (await CountAsync("TRUE")).ShouldBe(1);
    }

    private async Task WriteAsync(AuditEntry entry)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAuditLog>().WriteAsync(entry, CancellationToken);
    }

    private async Task<PostgresException> AppRoleFailsAsync(string sql)
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(_postgres.ConnectionString, CancellationToken);
        await using NpgsqlCommand command = new(sql, connection);
        return await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(CancellationToken));
    }

    // Counted as the app role: it may SELECT the log. The filter is a test constant.
    private async Task<long> CountAsync(string where)
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(_postgres.ConnectionString, CancellationToken);
        await using NpgsqlCommand command = new($"SELECT count(*) FROM audit.audit_log WHERE {where}", connection);
        return (long)(await command.ExecuteScalarAsync(CancellationToken))!;
    }
}
