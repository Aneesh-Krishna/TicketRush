using System.Net;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Persistence;
using TicketRush.IntegrationTests.Infrastructure;
using TicketRush.Modules.Identity;

namespace TicketRush.IntegrationTests.Identity;

// The seeders as TicketRush.MigrationService runs them: same registrations, migrator role, after the migrations.
public sealed class BootstrapAdminTests(PostgresFixture postgres) : IdentityTest(postgres)
{
    private const string AdminEmail = "root@example.com";
    private const string AdminPassword = "bootstrap admin passphrase";

    [Fact]
    public async Task Seeder_creates_a_confirmed_admin_who_can_log_in()
    {
        await RunSeedersAsync(AdminEmail, AdminPassword);

        (await AdminEmailsAsync()).ShouldBe([AdminEmail]);
        (await StatusOf(LoginAsync(AdminEmail, AdminPassword))).ShouldBe(HttpStatusCode.NoContent);
        (await AuditCountAsync("identity.admin_bootstrapped", AuditOutcome.Success)).ShouldBe(1);
    }

    [Fact]
    public async Task Seeder_run_twice_still_has_one_admin()
    {
        await RunSeedersAsync(AdminEmail, AdminPassword);
        await RunSeedersAsync(AdminEmail, AdminPassword);

        (await AdminEmailsAsync()).ShouldBe([AdminEmail]);
        (await ScalarAsync<long>("SELECT count(*) FROM identity.users")).ShouldBe(1);
    }

    [Fact]
    public async Task Seeder_does_not_bootstrap_a_second_admin_when_one_exists()
    {
        await RunSeedersAsync(AdminEmail, AdminPassword);

        await RunSeedersAsync("someone.else@example.com", AdminPassword);

        (await AdminEmailsAsync()).ShouldBe([AdminEmail]);
    }

    [Theory]
    [InlineData(null, AdminPassword)]
    [InlineData(AdminEmail, null)]
    [InlineData(null, null)]
    public async Task Seeder_without_configuration_does_nothing(string? email, string? password)
    {
        await RunSeedersAsync(email, password);

        (await ScalarAsync<long>("SELECT count(*) FROM identity.users")).ShouldBe(0);
    }

    [Fact]
    public async Task Seeder_promotes_an_existing_confirmed_account_and_keeps_its_password()
    {
        await RegisterConfirmedAsync(AdminEmail);

        await RunSeedersAsync(AdminEmail, AdminPassword);

        (await AdminEmailsAsync()).ShouldBe([AdminEmail]);
        (await StatusOf(LoginAsync(AdminEmail, Password))).ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Seeder_refuses_to_promote_an_unconfirmed_account()
    {
        // Anyone can register any address: an unconfirmed account may be an attacker's squat on the admin's email.
        await RegisterUnconfirmedAsync(AdminEmail);

        await RunSeedersAsync(AdminEmail, AdminPassword);

        (await AdminEmailsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Seeder_with_a_password_that_breaks_the_rules_fails_loudly()
    {
        InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>(() => RunSeedersAsync(AdminEmail, "short"));

        error.Message.ShouldContain("bootstrap admin");
        (await ScalarAsync<long>("SELECT count(*) FROM identity.users")).ShouldBe(0);
    }

    private async Task RunSeedersAsync(string? email, string? password)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Identity:BootstrapAdmin:Email"] = email,
                ["Identity:BootstrapAdmin:Password"] = password,
            })
            .Build();

        ServiceCollection services = new();
        services.AddSingleton(configuration);
        services.AddLogging();
        services.AddSingleton(_ => NpgsqlDataSource.Create(Postgres.MigratorConnectionString));
        services.AddSingleton<TimeProvider>(Time);
        services.AddAuditLog();
        services.AddIdentityDatabase();
        services.AddIdentitySeeding();

        await using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);
        foreach (IModuleSeeder seeder in provider.GetServices<IModuleSeeder>())
        {
            await seeder.SeedAsync(provider, CancellationToken);
        }
    }

    private async Task<List<string>> AdminEmailsAsync()
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(Postgres.ConnectionString, CancellationToken);
        await using NpgsqlCommand command = new(
            """
            SELECT u.email FROM identity.users u
            JOIN identity.user_roles ur ON ur.user_id = u.id
            JOIN identity.roles r ON r.id = ur.role_id
            WHERE r.name = 'Admin'
            """,
            connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(CancellationToken);

        List<string> emails = [];
        while (await reader.ReadAsync(CancellationToken))
        {
            emails.Add(reader.GetString(0));
        }

        return emails;
    }
}
