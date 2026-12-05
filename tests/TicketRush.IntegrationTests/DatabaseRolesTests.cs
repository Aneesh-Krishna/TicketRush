using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

// The database set up by postgres-init/02-roles-and-schemas.sh plus the migrations: one schema per module, owned by
// the migrator, and an app role that can use data but never change the schema.
public sealed class DatabaseRolesTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    private readonly PostgresFixture _postgres = postgres;

    public static TheoryData<string> Schemas() => ["identity", "catalog", "audit"];

    [Theory]
    [MemberData(nameof(Schemas))]
    public async Task Schema_exists_and_is_owned_by_the_migrator(string schema)
    {
        string? owner = await ScalarAsync<string?>(
            _postgres.AdminConnectionString,
            "SELECT pg_get_userbyid(nspowner) FROM pg_namespace WHERE nspname = @schema",
            ("schema", schema));

        owner.ShouldBe(PostgresFixture.MigratorRole);
    }

    [Theory]
    [MemberData(nameof(Schemas))]
    public async Task Schema_has_its_own_migrations_history_table(string schema)
    {
        bool exists = await ScalarAsync<bool>(
            _postgres.AdminConnectionString,
            "SELECT to_regclass(format('%I.%I', @schema, '__EFMigrationsHistory')) IS NOT NULL",
            ("schema", schema));

        exists.ShouldBeTrue();
    }

    [Theory]
    [InlineData(PostgresFixture.AppRole)]
    [InlineData(PostgresFixture.MigratorRole)]
    public async Task Role_has_no_cluster_wide_privileges(string role)
    {
        bool privileged = await ScalarAsync<bool>(
            _postgres.AdminConnectionString,
            "SELECT rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls FROM pg_roles WHERE rolname = @role",
            ("role", role));

        privileged.ShouldBeFalse();
    }

    [Fact]
    public async Task Api_connects_as_the_app_role()
    {
        NpgsqlDataSource dataSource = Factory.Services.GetRequiredService<NpgsqlDataSource>();
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(CancellationToken);
        await using NpgsqlCommand command = new("SELECT current_user", connection);

        (await command.ExecuteScalarAsync(CancellationToken)).ShouldBe(PostgresFixture.AppRole);
    }

    [Theory]
    [InlineData("identity")]
    [InlineData("catalog")]
    [InlineData("audit")]
    [InlineData("public")]
    public async Task App_role_cannot_create_table(string schema)
    {
        PostgresException error = await AppRoleFailsAsync($"CREATE TABLE \"{schema}\".probe (id int)");

        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task App_role_cannot_create_schema()
    {
        PostgresException error = await AppRoleFailsAsync("CREATE SCHEMA probe");

        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task App_role_cannot_drop_a_migrated_table()
    {
        PostgresException error = await AppRoleFailsAsync("DROP TABLE audit.audit_log");

        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    // The default privileges are what make every future module table usable by the app, with no GRANT in the migration.
    [Fact]
    public async Task Table_created_by_migrator_in_module_schema_is_readable_and_writable_by_app_role()
    {
        const string table = "identity.default_privileges_probe";
        await ExecuteAsync(_postgres.MigratorConnectionString, $"CREATE TABLE {table} (id int PRIMARY KEY, name text)");
        try
        {
            await ExecuteAsync(_postgres.ConnectionString, $"INSERT INTO {table} VALUES (1, 'a')");
            await ExecuteAsync(_postgres.ConnectionString, $"UPDATE {table} SET name = 'b' WHERE id = 1");
            (await ScalarAsync<string>(_postgres.ConnectionString, $"SELECT name FROM {table} WHERE id = 1")).ShouldBe("b");
            await ExecuteAsync(_postgres.ConnectionString, $"DELETE FROM {table} WHERE id = 1");
        }
        finally
        {
            await ExecuteAsync(_postgres.MigratorConnectionString, $"DROP TABLE {table}");
        }
    }

    private async Task<PostgresException> AppRoleFailsAsync(string sql) =>
        await Should.ThrowAsync<PostgresException>(() => ExecuteAsync(_postgres.ConnectionString, sql));

    // SQL here is test constants only; values go in as parameters.
    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(connectionString, CancellationToken);
        await using NpgsqlCommand command = new(sql, connection);
        await command.ExecuteNonQueryAsync(CancellationToken);
    }

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(connectionString, CancellationToken);
        await using NpgsqlCommand command = new(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync(CancellationToken))!;
    }
}
