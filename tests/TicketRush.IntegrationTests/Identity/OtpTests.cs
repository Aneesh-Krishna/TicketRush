using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

public sealed class OtpTests(PostgresFixture postgres) : IdentityTest(postgres)
{
    private const string Email = "grace@example.com";

    // ---- Request ----

    [Fact]
    public async Task Request_for_a_confirmed_account_returns_202_and_emails_a_six_digit_code()
    {
        Guid userId = await RegisterConfirmedAsync(Email);

        (await StatusOf(RequestOtpAsync(Email))).ShouldBe(HttpStatusCode.Accepted);

        LastOtpCodeTo(Email).Length.ShouldBe(6);
        (await AuditCountAsync("identity.otp_requested", AuditOutcome.Success, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task Request_for_an_unknown_email_returns_202_and_sends_nothing()
    {
        (await StatusOf(RequestOtpAsync("nobody@example.com"))).ShouldBe(HttpStatusCode.Accepted);

        Emails.SentTo("nobody@example.com").ShouldBeEmpty();
        (await AuditCountAsync("identity.otp_requested", AuditOutcome.Failure)).ShouldBe(1);
    }

    [Fact]
    public async Task Request_for_an_unconfirmed_account_returns_202_and_sends_no_code()
    {
        await RegisterUnconfirmedAsync(Email);
        int before = Emails.SentTo(Email).Count; // the confirmation email

        (await StatusOf(RequestOtpAsync(Email))).ShouldBe(HttpStatusCode.Accepted);

        Emails.SentTo(Email).Count.ShouldBe(before);
    }

    [Fact]
    public async Task Request_stores_only_the_peppered_hmac_of_the_code()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        await StatusOf(RequestOtpAsync(Email));
        string code = LastOtpCodeTo(Email);

        byte[] stored = await ScalarAsync<byte[]>("SELECT code_hash FROM identity.otp_codes WHERE user_id = @user", ("user", userId));

        stored.ShouldBe(HMACSHA256.HashData(Convert.FromBase64String(TicketRushApiFactory.OtpPepper), Encoding.ASCII.GetBytes(code)));
        stored.ShouldNotBe(SHA256.HashData(Encoding.ASCII.GetBytes(code)));
    }

    [Fact]
    public async Task Request_replaces_the_previous_code_so_each_user_has_one_row()
    {
        Guid userId = await RegisterConfirmedAsync(Email);

        await StatusOf(RequestOtpAsync(Email));
        await StatusOf(RequestOtpAsync(Email));

        (await ScalarAsync<long>("SELECT count(*) FROM identity.otp_codes WHERE user_id = @user", ("user", userId))).ShouldBe(1);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"email":"not-an-email"}""")]
    public async Task Request_with_an_invalid_email_returns_400(string body)
    {
        (await StatusOf(PostAsync("otp/request", body))).ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---- Verify: success ----

    [Fact]
    public async Task Verify_with_the_emailed_code_signs_in()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        using HttpResponseMessage response = await VerifyOtpAsync(Email, code);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AuthTokens tokens = await TokensFromAsync(response);
        (await StatusOf(GetWithTokenAsync(TestPipelineStartupFilter.ProtectedPath, tokens.AccessToken))).ShouldBe(HttpStatusCode.OK);
        (await StatusOf(RefreshAsync(tokens.RefreshToken))).ShouldBe(HttpStatusCode.OK);
        (await AuditCountAsync("identity.otp_login", AuditOutcome.Success, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task Verify_matches_the_email_case_insensitively()
    {
        await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        (await StatusOf(VerifyOtpAsync("GRACE@Example.com", code))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Verify_in_cookie_mode_sets_the_token_cookies()
    {
        await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        using HttpResponseMessage response = await HttpsClient.PostAsJsonAsync(
            new Uri("/api/v1/identity/otp/verify?mode=cookie", UriKind.Relative), new { email = Email, code }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string[] cookies = response.Headers.GetValues("Set-Cookie").ToArray();
        cookies.ShouldContain(cookie => cookie.StartsWith("__Host-access=", StringComparison.Ordinal));
        cookies.ShouldContain(cookie => cookie.StartsWith("__Secure-refresh=", StringComparison.Ordinal));
    }

    // ---- Verify: expiry (FakeTimeProvider) ----

    [Fact]
    public async Task Verify_after_five_minutes_fails()
    {
        await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        Time.Advance(TimeSpan.FromMinutes(5));

        using HttpResponseMessage response = await VerifyOtpAsync(Email, code);
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_otp");
    }

    [Fact]
    public async Task Verify_just_before_five_minutes_succeeds()
    {
        await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        Time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));

        (await StatusOf(VerifyOtpAsync(Email, code))).ShouldBe(HttpStatusCode.OK);
    }

    // ---- Verify: attempts ----

    [Fact]
    public async Task Verify_sixth_attempt_fails_even_with_the_right_code()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            (await StatusOf(VerifyOtpAsync(Email, WrongCode(code)))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        using HttpResponseMessage sixth = await VerifyOtpAsync(Email, code);

        sixth.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(sixth)).ShouldBe("identity.invalid_otp");
        (await AuditCountAsync("identity.otp_login", AuditOutcome.Denied, userId)).ShouldBe(1);
        (await ScalarAsync<int>("SELECT attempts FROM identity.otp_codes WHERE user_id = @user", ("user", userId))).ShouldBe(5);
    }

    [Fact]
    public async Task Verify_fifth_attempt_with_the_right_code_still_succeeds()
    {
        await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        for (int attempt = 1; attempt <= 4; attempt++)
        {
            (await StatusOf(VerifyOtpAsync(Email, WrongCode(code)))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await StatusOf(VerifyOtpAsync(Email, code))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Verify_parallel_wrong_guesses_never_exceed_five_attempts()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        // 10 = the per-email verify limit, so every request reaches the attempt counter.
        HttpStatusCode[] statuses = await InParallelAsync(10, () => VerifyOtpAsync(Email, WrongCode(code)));

        statuses.ShouldAllBe(status => status == HttpStatusCode.Unauthorized);
        (await ScalarAsync<int>("SELECT attempts FROM identity.otp_codes WHERE user_id = @user", ("user", userId))).ShouldBe(5);
    }

    // ---- Verify: single use ----

    [Fact]
    public async Task Verify_a_code_cannot_be_used_twice()
    {
        await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();
        (await StatusOf(VerifyOtpAsync(Email, code))).ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage second = await VerifyOtpAsync(Email, code);

        second.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(second)).ShouldBe("identity.invalid_otp");
    }

    [Fact]
    public async Task Verify_parallel_requests_with_the_right_code_give_exactly_one_session()
    {
        await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        HttpStatusCode[] statuses = await InParallelAsync(5, () => VerifyOtpAsync(Email, code));

        statuses.Count(status => status == HttpStatusCode.OK).ShouldBe(1);
        statuses.Count(status => status == HttpStatusCode.Unauthorized).ShouldBe(4);
    }

    // ---- Verify: superseded ----

    [Fact]
    public async Task Verify_with_a_superseded_code_fails_and_the_new_code_works()
    {
        await RegisterConfirmedAsync(Email);
        string first = await RequestCodeAsync();
        string second = await RequestCodeAsync();
        if (second == first)
        {
            // 1 in a million: the new code happens to equal the old one, which would prove nothing.
            second = await RequestCodeAsync();
        }

        second.ShouldNotBe(first);

        (await StatusOf(VerifyOtpAsync(Email, first))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusOf(VerifyOtpAsync(Email, second))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Request_gives_the_new_code_fresh_attempts()
    {
        await RegisterConfirmedAsync(Email);
        string first = await RequestCodeAsync();
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            await StatusOf(VerifyOtpAsync(Email, WrongCode(first)));
        }

        string second = await RequestCodeAsync();

        (await StatusOf(VerifyOtpAsync(Email, second))).ShouldBe(HttpStatusCode.OK);
    }

    // ---- Verify: other failures look the same ----

    [Fact]
    public async Task Verify_failures_are_indistinguishable()
    {
        await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        using HttpResponseMessage wrongCode = await VerifyOtpAsync(Email, WrongCode(code));
        using HttpResponseMessage unknownEmail = await VerifyOtpAsync("nobody@example.com", code);
        await RegisterConfirmedAsync("nocode@example.com");
        using HttpResponseMessage noCodeRequested = await VerifyOtpAsync("nocode@example.com", code);

        wrongCode.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        unknownEmail.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        noCodeRequested.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        string body = await ComparableBodyAsync(wrongCode);
        (await ComparableBodyAsync(unknownEmail)).ShouldBe(body);
        (await ComparableBodyAsync(noCodeRequested)).ShouldBe(body);
    }

    [Fact]
    public async Task Verify_on_a_locked_out_account_fails_even_with_the_right_code()
    {
        await RegisterConfirmedAsync(Email);
        for (int i = 0; i < 5; i++)
        {
            (await StatusOf(LoginAsync(Email, "the wrong password entirely"))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        string code = await RequestCodeAsync();

        (await StatusOf(VerifyOtpAsync(Email, code))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("abcdef")]
    [InlineData("")]
    public async Task Verify_with_a_malformed_code_returns_400(string code)
    {
        (await StatusOf(VerifyOtpAsync(Email, code))).ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---- Per-email rate limits (the per-IP limit is RateLimitingTests) ----

    [Fact]
    public async Task Request_over_the_per_email_limit_still_returns_202_but_sends_nothing()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        int before = Emails.SentTo(Email).Count;

        // Default limit: 3 per 15 minutes. Different spellings normalize to the same email, so they share it.
        string[] spellings = [Email, "GRACE@example.com", "Grace@Example.COM", Email];
        foreach (string spelling in spellings)
        {
            (await StatusOf(RequestOtpAsync(spelling))).ShouldBe(HttpStatusCode.Accepted);
        }

        Emails.SentTo(Email).Count.ShouldBe(before + 3);
        (await AuditCountAsync("identity.otp_requested", AuditOutcome.Denied)).ShouldBe(1);
    }

    [Fact]
    public async Task Request_limit_for_one_email_does_not_affect_another()
    {
        await RegisterConfirmedAsync(Email);
        await RegisterConfirmedAsync("other@example.com");
        for (int i = 0; i < 4; i++)
        {
            await StatusOf(RequestOtpAsync(Email));
        }

        (await StatusOf(RequestOtpAsync("other@example.com"))).ShouldBe(HttpStatusCode.Accepted);
        LastOtpCodeTo("other@example.com").Length.ShouldBe(6);
    }

    [Fact]
    public async Task Verify_over_the_per_email_limit_returns_429()
    {
        await RegisterConfirmedAsync(Email);
        string code = await RequestCodeAsync();

        // Default limit: 10 per 15 minutes, counted for every attempt (here an unknown address, so nothing else interferes).
        for (int i = 0; i < 10; i++)
        {
            (await StatusOf(VerifyOtpAsync("nobody@example.com", code))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        using HttpResponseMessage limited = await VerifyOtpAsync("nobody@example.com", code);

        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await ErrorCodeAsync(limited)).ShouldBe("identity.otp_rate_limited");
        (await StatusOf(VerifyOtpAsync(Email, code))).ShouldBe(HttpStatusCode.OK); // other emails unaffected
    }

    // ---- Helpers ----

    private async Task<string> RequestCodeAsync()
    {
        (await StatusOf(RequestOtpAsync(Email))).ShouldBe(HttpStatusCode.Accepted);
        return LastOtpCodeTo(Email);
    }

    /// <summary>A valid-looking code that is certainly not <paramref name="code"/>.</summary>
    private static string WrongCode(string code) => code == "000000" ? "000001" : "000000";

    private static async Task<HttpStatusCode[]> InParallelAsync(int count, Func<Task<HttpResponseMessage>> send)
    {
        // Released together, so the requests really overlap.
        using SemaphoreSlim start = new(0);
        Task<HttpStatusCode>[] requests = Enumerable.Range(0, count)
            .Select(async _ =>
            {
                await start.WaitAsync(CancellationToken);
                return await StatusOf(send());
            })
            .ToArray();
        start.Release(count);
        return await Task.WhenAll(requests);
    }
}
