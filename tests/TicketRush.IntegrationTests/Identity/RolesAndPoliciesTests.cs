using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using TicketRush.IntegrationTests.Infrastructure;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.IntegrationTests.Identity;

// Policies are checked through IAuthorizationService with hand-made principals, so each rule is tested on its own.
// AccessTokenTests covers the same rules end to end, with real bearer tokens.
public sealed class RolesAndPoliciesTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    private readonly PostgresFixture _postgres = postgres;

    [Fact]
    public async Task Migration_seeds_the_three_roles()
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(_postgres.ConnectionString, CancellationToken);
        await using NpgsqlCommand command = new("SELECT name, normalized_name FROM identity.roles ORDER BY name", connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(CancellationToken);

        List<(string Name, string Normalized)> roles = [];
        while (await reader.ReadAsync(CancellationToken))
        {
            roles.Add((reader.GetString(0), reader.GetString(1)));
        }

        roles.ShouldBe([("Admin", "ADMIN"), ("Customer", "CUSTOMER"), ("Organizer", "ORGANIZER")]);
    }

    [Theory]
    [InlineData(AppPolicies.Organizer, AppRoles.Organizer, true)]
    [InlineData(AppPolicies.Organizer, AppRoles.Admin, true)]
    [InlineData(AppPolicies.Organizer, AppRoles.Customer, false)]
    [InlineData(AppPolicies.Admin, AppRoles.Admin, true)]
    [InlineData(AppPolicies.Admin, AppRoles.Organizer, false)]
    [InlineData(AppPolicies.Admin, AppRoles.Customer, false)]
    public async Task Policy_allows_only_the_right_roles(string policy, string role, bool allowed)
    {
        ClaimsPrincipal user = new(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], authenticationType: "Test"));

        AuthorizationResult result = await AuthorizeAsync(user, policy);

        result.Succeeded.ShouldBe(allowed);
    }

    [Theory]
    [InlineData(AppPolicies.Organizer)]
    [InlineData(AppPolicies.Admin)]
    public async Task Policy_refuses_an_anonymous_caller(string policy)
    {
        AuthorizationResult result = await AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity()), policy);

        result.Succeeded.ShouldBeFalse();
    }

    [Fact]
    public async Task Policy_refuses_an_unauthenticated_identity_that_claims_the_admin_role()
    {
        // No authentication type = not authenticated, whatever claims it carries.
        ClaimsPrincipal forged = new(new ClaimsIdentity([new Claim(ClaimTypes.Role, AppRoles.Admin)]));

        (await AuthorizeAsync(forged, AppPolicies.Admin)).Succeeded.ShouldBeFalse();
    }

    private async Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, string policy)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, policy);
    }
}
