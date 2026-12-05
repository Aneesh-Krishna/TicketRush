using System.Net;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

public sealed class LoginTests(PostgresFixture postgres) : IdentityTest(postgres)
{
    private const string Email = "linus@example.com";
    private const string WrongPassword = "definitely not it";

    [Fact]
    public async Task Login_confirmed_user_with_the_right_password_returns_204_and_audits_success()
    {
        Guid userId = await RegisterConfirmedAsync(Email);

        (await StatusOf(LoginAsync(Email))).ShouldBe(HttpStatusCode.NoContent);

        (await AuditCountAsync("identity.login", AuditOutcome.Success, userId)).ShouldBe(1);
        (await ScalarAsync<string>("SELECT actor_id FROM audit.audit_log WHERE action = 'identity.login'")).ShouldBe(userId.ToString());
    }

    [Fact]
    public async Task Login_is_case_insensitive_on_the_email()
    {
        await RegisterConfirmedAsync(Email);

        (await StatusOf(LoginAsync("LINUS@example.com"))).ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Login_unconfirmed_user_with_the_right_password_returns_401()
    {
        (Guid userId, _) = await RegisterUnconfirmedAsync(Email);

        using HttpResponseMessage response = await LoginAsync(Email);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_credentials");
        (await AuditCountAsync("identity.login", AuditOutcome.Denied, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task Login_wrong_password_returns_401_problem_details_and_audits_failure()
    {
        Guid userId = await RegisterConfirmedAsync(Email);

        using HttpResponseMessage response = await LoginAsync(Email, WrongPassword);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        (await AuditCountAsync("identity.login", AuditOutcome.Failure, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task Login_unknown_email_audits_a_failure_with_no_actor_or_target()
    {
        (await StatusOf(LoginAsync("ghost@example.com"))).ShouldBe(HttpStatusCode.Unauthorized);

        (await ScalarAsync<long>(
            "SELECT count(*) FROM audit.audit_log WHERE action = 'identity.login' AND outcome = 'Failure' AND actor_id IS NULL AND target IS NULL"))
            .ShouldBe(1);
    }

    [Fact]
    public async Task Login_failures_all_return_the_same_401_problem_details()
    {
        await RegisterConfirmedAsync(Email);
        await RegisterUnconfirmedAsync("unconfirmed@example.com");
        await RegisterConfirmedAsync("locked@example.com");
        for (int i = 0; i < 5; i++)
        {
            (await StatusOf(LoginAsync("locked@example.com", WrongPassword))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        using HttpResponseMessage wrongPassword = await LoginAsync(Email, WrongPassword);
        using HttpResponseMessage unknownEmail = await LoginAsync("ghost@example.com");
        using HttpResponseMessage unconfirmed = await LoginAsync("unconfirmed@example.com");
        using HttpResponseMessage lockedOut = await LoginAsync("locked@example.com");

        string expected = await ComparableBodyAsync(wrongPassword);
        foreach (HttpResponseMessage response in new[] { unknownEmail, unconfirmed, lockedOut })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await ComparableBodyAsync(response)).ShouldBe(expected);
        }
    }

    [Fact]
    public async Task Login_locks_the_account_on_the_sixth_attempt()
    {
        Guid userId = await RegisterConfirmedAsync(Email);

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            (await StatusOf(LoginAsync(Email, WrongPassword))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        // 6th attempt, with the RIGHT password: still refused, because the 5th failure locked the account.
        (await StatusOf(LoginAsync(Email))).ShouldBe(HttpStatusCode.Unauthorized);

        (await AuditCountAsync("identity.lockout", AuditOutcome.Denied, userId)).ShouldBe(1);
        (await AuditCountAsync("identity.login", AuditOutcome.Denied, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task Login_four_failures_do_not_lock_the_account()
    {
        await RegisterConfirmedAsync(Email);

        for (int attempt = 1; attempt <= 4; attempt++)
        {
            (await StatusOf(LoginAsync(Email, WrongPassword))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await StatusOf(LoginAsync(Email))).ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Login_lockout_lasts_15_minutes()
    {
        await RegisterConfirmedAsync(Email);
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            (await StatusOf(LoginAsync(Email, WrongPassword))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        Time.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        (await StatusOf(LoginAsync(Email))).ShouldBe(HttpStatusCode.Unauthorized);

        Time.Advance(TimeSpan.FromSeconds(2));
        (await StatusOf(LoginAsync(Email))).ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Login_success_resets_the_failure_count()
    {
        await RegisterConfirmedAsync(Email);

        for (int attempt = 1; attempt <= 4; attempt++)
        {
            (await StatusOf(LoginAsync(Email, WrongPassword))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await StatusOf(LoginAsync(Email))).ShouldBe(HttpStatusCode.NoContent);

        for (int attempt = 1; attempt <= 4; attempt++)
        {
            (await StatusOf(LoginAsync(Email, WrongPassword))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await StatusOf(LoginAsync(Email))).ShouldBe(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("", Password)]
    [InlineData("not-an-email", Password)]
    [InlineData(Email, "")]
    public async Task Login_invalid_input_returns_400(string email, string password)
    {
        (await StatusOf(LoginAsync(email, password))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Login_password_over_128_characters_returns_400()
    {
        (await StatusOf(LoginAsync(Email, new string('x', 129)))).ShouldBe(HttpStatusCode.BadRequest);
    }
}
