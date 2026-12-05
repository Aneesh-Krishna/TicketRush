using System.Net;
using System.Security.Cryptography;

using Microsoft.AspNetCore.WebUtilities;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

public sealed class RefreshTokenTests(PostgresFixture postgres) : IdentityTest(postgres)
{
    private const string Email = "grace@example.com";

    // ---- Rotation ----

    [Fact]
    public async Task Refresh_with_a_fresh_token_returns_new_tokens_and_audits_success()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);

        AuthTokens refreshed = await RefreshForTokensAsync(login.RefreshToken);

        refreshed.RefreshToken.ShouldNotBe(login.RefreshToken);
        refreshed.AccessToken.ShouldNotBe(login.AccessToken);
        refreshed.TokenType.ShouldBe("Bearer");
        refreshed.ExpiresIn.ShouldBe(600);
        (await StatusOf(GetWithTokenAsync(TestPipelineStartupFilter.ProtectedPath, refreshed.AccessToken))).ShouldBe(HttpStatusCode.OK);
        (await AuditCountAsync("identity.token_refresh", AuditOutcome.Success, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task Refresh_rotation_chains_and_keeps_one_family()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        AuthTokens tokens = await LoginForTokensAsync(Email);

        for (int i = 0; i < 3; i++)
        {
            tokens = await RefreshForTokensAsync(tokens.RefreshToken);
        }

        (await ScalarAsync<long>("SELECT count(DISTINCT family_id) FROM identity.refresh_tokens WHERE user_id = @user", ("user", userId))).ShouldBe(1);
        (await ScalarAsync<long>("SELECT count(*) FROM identity.refresh_tokens WHERE user_id = @user", ("user", userId))).ShouldBe(4);
        (await ScalarAsync<long>("SELECT count(*) FROM identity.refresh_tokens WHERE user_id = @user AND consumed_at IS NULL", ("user", userId))).ShouldBe(1);

        // Every consumed token points at the one that replaced it.
        (await ScalarAsync<long>("SELECT count(*) FROM identity.refresh_tokens WHERE consumed_at IS NOT NULL AND replaced_by IS NULL")).ShouldBe(0);
    }

    [Fact]
    public async Task Refresh_issues_a_new_refresh_token_with_a_full_lifetime()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);
        login.RefreshTokenExpiresAt.ShouldBe(TicketRushApiFactory.StartTime + TimeSpan.FromDays(14));

        Time.Advance(TimeSpan.FromDays(1));
        AuthTokens refreshed = await RefreshForTokensAsync(login.RefreshToken);

        refreshed.RefreshTokenExpiresAt.ShouldBe(TicketRushApiFactory.StartTime + TimeSpan.FromDays(15));
    }

    // ---- Reuse detection ----

    [Fact]
    public async Task Refresh_reusing_an_old_token_revokes_the_family_so_the_newer_token_dies_too()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);
        AuthTokens second = await RefreshForTokensAsync(login.RefreshToken);

        using HttpResponseMessage reuse = await RefreshAsync(login.RefreshToken);

        reuse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(reuse)).ShouldBe("identity.invalid_refresh_token");
        (await StatusOf(RefreshAsync(second.RefreshToken))).ShouldBe(HttpStatusCode.Unauthorized);
        (await AuditCountAsync("identity.refresh_token_reuse", AuditOutcome.Denied, userId)).ShouldBeGreaterThanOrEqualTo(1);
        (await ScalarAsync<long>("SELECT count(*) FROM identity.refresh_tokens WHERE revoked_at IS NULL")).ShouldBe(0);
    }

    [Fact]
    public async Task Refresh_reuse_leaves_the_users_other_sessions_alone()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens laptop = await LoginForTokensAsync(Email);
        AuthTokens phone = await LoginForTokensAsync(Email);
        await RefreshForTokensAsync(laptop.RefreshToken);

        (await StatusOf(RefreshAsync(laptop.RefreshToken))).ShouldBe(HttpStatusCode.Unauthorized);

        (await StatusOf(RefreshAsync(phone.RefreshToken))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refresh_parallel_requests_with_the_same_token_give_exactly_one_success()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);

        // Released together, so the requests really overlap (TestServer runs each on its own scope and DbContext).
        const int parallel = 8;
        using SemaphoreSlim start = new(0);
        Task<HttpResponseMessage>[] requests = Enumerable.Range(0, parallel)
            .Select(async _ =>
            {
                await start.WaitAsync(CancellationToken);
                return await RefreshAsync(login.RefreshToken);
            })
            .ToArray();
        start.Release(parallel);
        HttpResponseMessage[] responses = await Task.WhenAll(requests);

        try
        {
            responses.Count(response => response.StatusCode == HttpStatusCode.OK).ShouldBe(1);
            responses.Count(response => response.StatusCode == HttpStatusCode.Unauthorized).ShouldBe(parallel - 1);

            // The losers count as reuse, so the winner's new token was revoked with the family.
            AuthTokens winner = await TokensFromAsync(responses.Single(response => response.StatusCode == HttpStatusCode.OK));
            (await StatusOf(RefreshAsync(winner.RefreshToken))).ShouldBe(HttpStatusCode.Unauthorized);
            (await AuditCountAsync("identity.refresh_token_reuse", AuditOutcome.Denied, userId)).ShouldBeGreaterThanOrEqualTo(1);
        }
        finally
        {
            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }
    }

    // ---- Expiry ----

    [Fact]
    public async Task Refresh_with_an_expired_token_returns_401_without_counting_as_reuse()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);

        Time.Advance(TimeSpan.FromDays(14));

        using HttpResponseMessage response = await RefreshAsync(login.RefreshToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_refresh_token");
        (await AuditCountAsync("identity.token_refresh", AuditOutcome.Failure, userId)).ShouldBe(1);
        (await AuditCountAsync("identity.refresh_token_reuse", AuditOutcome.Denied)).ShouldBe(0);
    }

    [Fact]
    public async Task Refresh_just_before_the_token_expires_succeeds()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);

        Time.Advance(TimeSpan.FromDays(14) - TimeSpan.FromSeconds(1));

        (await StatusOf(RefreshAsync(login.RefreshToken))).ShouldBe(HttpStatusCode.OK);
    }

    // ---- Unknown and malformed tokens ----

    [Fact]
    public async Task Refresh_with_an_unknown_token_returns_401_and_audits_a_failure()
    {
        string unknown = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        using HttpResponseMessage response = await RefreshAsync(unknown);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_refresh_token");
        (await AuditCountAsync("identity.token_refresh", AuditOutcome.Failure)).ShouldBe(1);
    }

    [Theory]
    [InlineData("not base64url!")]
    [InlineData("c2hvcnQ")] // valid Base64Url, but 5 bytes instead of 32
    public async Task Refresh_with_a_malformed_token_returns_the_same_401(string token)
    {
        using HttpResponseMessage response = await RefreshAsync(token);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_refresh_token");
    }

    [Theory]
    [InlineData("""{"refreshToken":""}""")]
    [InlineData("{}")]
    public async Task Refresh_without_a_token_returns_400(string body)
    {
        (await StatusOf(PostAsync("refresh", body))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Refresh_with_an_overlong_token_returns_400()
    {
        (await StatusOf(RefreshAsync(new string('a', 65)))).ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---- Storage ----

    [Fact]
    public async Task Refresh_tokens_are_stored_only_as_their_sha256_hash()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);

        byte[] stored = await ScalarAsync<byte[]>("SELECT token_hash FROM identity.refresh_tokens WHERE user_id = @user", ("user", userId));

        stored.ShouldBe(SHA256.HashData(WebEncoders.Base64UrlDecode(login.RefreshToken)));
        WebEncoders.Base64UrlDecode(login.RefreshToken).Length.ShouldBe(32);
    }

    // ---- Logout ----

    [Fact]
    public async Task Logout_revokes_the_family_and_audits_it()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);
        AuthTokens current = await RefreshForTokensAsync(login.RefreshToken);

        (await StatusOf(LogoutAsync(current.RefreshToken))).ShouldBe(HttpStatusCode.NoContent);

        (await StatusOf(RefreshAsync(current.RefreshToken))).ShouldBe(HttpStatusCode.Unauthorized);
        (await AuditCountAsync("identity.logout", AuditOutcome.Success, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task Logout_leaves_the_users_other_sessions_alone()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens laptop = await LoginForTokensAsync(Email);
        AuthTokens phone = await LoginForTokensAsync(Email);

        (await StatusOf(LogoutAsync(laptop.RefreshToken))).ShouldBe(HttpStatusCode.NoContent);

        (await StatusOf(RefreshAsync(phone.RefreshToken))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Logout_with_an_unknown_token_returns_204_and_changes_nothing()
    {
        string unknown = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        (await StatusOf(LogoutAsync(unknown))).ShouldBe(HttpStatusCode.NoContent);
        (await StatusOf(LogoutAsync("not base64url!"))).ShouldBe(HttpStatusCode.NoContent);

        (await AuditCountAsync("identity.logout", AuditOutcome.Success)).ShouldBe(0);
    }

    [Fact]
    public async Task Logout_without_a_token_returns_400()
    {
        (await StatusOf(PostAsync("logout", "{}"))).ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---- Password reset ----

    [Fact]
    public async Task ResetPassword_revokes_every_session_of_the_user()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens laptop = await LoginForTokensAsync(Email);
        AuthTokens phone = await LoginForTokensAsync(Email);
        await RegisterConfirmedAsync("other@example.com");
        AuthTokens otherUser = await LoginForTokensAsync("other@example.com");

        (await StatusOf(ForgotPasswordAsync(Email))).ShouldBe(HttpStatusCode.Accepted);
        (Guid userId, string token) = InMemoryEmailSender.TokenLinkIn(LastEmailTo(Email));
        (await StatusOf(ResetPasswordAsync(userId, token))).ShouldBe(HttpStatusCode.NoContent);

        (await StatusOf(RefreshAsync(laptop.RefreshToken))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusOf(RefreshAsync(phone.RefreshToken))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusOf(RefreshAsync(otherUser.RefreshToken))).ShouldBe(HttpStatusCode.OK);
    }
}
