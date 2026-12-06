using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

/// <summary>
/// "Sign in with Google" end to end, against <see cref="FakeOidcProvider"/>. Each test plays the browser: it starts the
/// challenge with redirects off, reads state, nonce and code_challenge from the Location header, keeps the correlation
/// and nonce cookies, has the fake Google issue a code for an ID token built for that test, then calls /signin-oidc and
/// the callback with those cookies, exactly as a browser would.
/// </summary>
public sealed class GoogleSignInTests(PostgresFixture postgres)
    : IdentityTest(postgres, new Dictionary<string, string?> { ["Identity:Google:MetadataAddress"] = FakeOidcProvider.MetadataAddress.ToString() })
{
    private const string GoogleEmail = "gina@gmail.test";
    private const string GoogleSubject = "109876543210987654321";
    private const string LocalEmail = "lou@example.test";
    private const string ReturnUrl = TicketRushApiFactory.GoogleReturnUrl;
    private const string ChallengePath = "/api/v1/identity/external/google";
    private const string CompletionPath = "/api/v1/identity/external/google/callback";

    private HttpClient? _browser;

    /// <summary>HTTPS (the OIDC cookies are Secure), no automatic redirects and no cookie jar: every hop is explicit.</summary>
    private HttpClient Browser => _browser ??= Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = false,
    });

    private FakeOidcProvider Oidc => Factory.Oidc;

    /// <summary>The authorization code the fake Google issued in the last <see cref="FinishAsync"/>.</summary>
    private string? _lastCode;

    public override async ValueTask DisposeAsync()
    {
        _browser?.Dispose();
        await base.DisposeAsync();
    }

    // ---- The challenge ----

    [Fact]
    public async Task Challenge_redirects_to_the_provider_with_code_flow_pkce_state_and_nonce()
    {
        Challenge challenge = await StartSignInAsync();

        challenge.Location.GetLeftPart(UriPartial.Path).ShouldBe($"{FakeOidcProvider.Issuer}/authorize");
        challenge.Query["response_type"].ShouldBe("code");
        challenge.Query["client_id"].ShouldBe(FakeOidcProvider.ClientId);
        challenge.Query["redirect_uri"].ShouldBe("https://localhost/signin-oidc");
        challenge.Query["scope"].Split(' ').ShouldBe(["openid", "email", "profile"], ignoreOrder: true);
        challenge.Query["code_challenge_method"].ShouldBe("S256");
        challenge.CodeChallenge.Length.ShouldBe(43); // Base64Url of a SHA-256
        challenge.State.ShouldNotBeNullOrEmpty();
        challenge.Nonce.ShouldNotBeNullOrEmpty();
        challenge.Query.ContainsKey("client_secret").ShouldBeFalse();
        challenge.Cookies.Keys.ShouldContain(name => name.StartsWith(".AspNetCore.Correlation.", StringComparison.Ordinal));
        challenge.Cookies.Keys.ShouldContain(name => name.StartsWith(".AspNetCore.OpenIdConnect.Nonce.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("https://evil.example/auth/google")]
    [InlineData("https://app.ticketrush.test@evil.example/auth/google")]
    [InlineData("//evil.example/auth/google")]
    [InlineData("/auth/google")]
    [InlineData(ReturnUrl + "?next=https://evil.example")]
    public async Task Challenge_refuses_a_return_url_not_on_the_allow_list(string returnUrl)
    {
        using HttpResponseMessage response = await GetChallengeAsync(returnUrl);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Headers.Location.ShouldBeNull();
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_return_url");
    }

    [Fact]
    public async Task Challenge_without_a_return_url_is_400()
    {
        using HttpResponseMessage response = await Browser.GetAsync(new Uri(ChallengePath, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Headers.Location.ShouldBeNull();
    }

    // ---- Signing in ----

    [Fact]
    public async Task First_sign_in_creates_a_passwordless_user_and_redirects_with_a_one_time_code()
    {
        using HttpResponseMessage response = await FinishAsync(await StartSignInAsync());

        string code = ReturnedTo(response)["code"];
        code.ShouldNotBeNullOrEmpty();
        Oidc.WasRedeemedWithValidPkce(_lastCode!).ShouldBeTrue();

        Guid userId = await GoogleLoginOwnerAsync(GoogleSubject);
        (await UserCountAsync()).ShouldBe(1);
        (await ScalarAsync<bool>("SELECT password_hash IS NULL FROM identity.users WHERE id = @id", ("id", userId))).ShouldBeTrue();
        (await ScalarAsync<bool>("SELECT email_confirmed FROM identity.users WHERE id = @id", ("id", userId))).ShouldBeTrue();
        (await ScalarAsync<string>("SELECT email FROM identity.users WHERE id = @id", ("id", userId))).ShouldBe(GoogleEmail);
        (await AuditCountAsync("identity.external_login", AuditOutcome.Success, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task Exchanging_the_code_returns_tokens_for_the_google_user()
    {
        string code = await SignInForCodeAsync();

        AuthTokens tokens = await ExchangeForTokensAsync(code);

        new JsonWebToken(tokens.AccessToken).Subject.ShouldBe((await GoogleLoginOwnerAsync(GoogleSubject)).ToString("D"));
        tokens.RefreshToken.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Sign_in_with_an_already_known_google_account_returns_the_same_user()
    {
        AuthTokens first = await ExchangeForTokensAsync(await SignInForCodeAsync());

        AuthTokens second = await ExchangeForTokensAsync(await SignInForCodeAsync());

        new JsonWebToken(second.AccessToken).Subject.ShouldBe(new JsonWebToken(first.AccessToken).Subject);
        (await UserCountAsync()).ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sign_in_never_links_to_a_local_account_on_email_alone(bool localEmailConfirmed)
    {
        if (localEmailConfirmed)
        {
            await RegisterConfirmedAsync(GoogleEmail);
        }
        else
        {
            await RegisterUnconfirmedAsync(GoogleEmail);
        }

        using HttpResponseMessage response = await FinishAsync(await StartSignInAsync());

        IReadOnlyDictionary<string, string> query = ReturnedTo(response);
        query["error"].ShouldBe("link_required");
        query.ContainsKey("code").ShouldBeFalse();
        (await UserCountAsync()).ShouldBe(1);
        (await GoogleLoginCountAsync()).ShouldBe(0);
    }

    // ---- Everything that must fail, and create nothing ----

    public enum BadIdToken
    {
        WrongNonce,
        SignedByForeignKey,
        Expired,
        WrongAudience,
        WrongIssuer,
    }

    /// <param name="expectedError">The IdentityModel error the handler logs, proving the token failed for this reason.</param>
    [Theory]
    // The handler finds the nonce cookie by the nonce in the token: a different nonce finds no cookie (IDX21323).
    [InlineData(BadIdToken.WrongNonce, "IDX21323")]
    [InlineData(BadIdToken.SignedByForeignKey, "IDX10511")] // signature doesn't verify with the published key
    [InlineData(BadIdToken.Expired, "IDX10230")]            // lifetime check (our clock-aware validator) said no
    [InlineData(BadIdToken.WrongAudience, "IDX10214")]
    [InlineData(BadIdToken.WrongIssuer, "IDX10205")]
    public async Task An_invalid_id_token_is_rejected_and_creates_no_user(BadIdToken bad, string expectedError)
    {
        DateTimeOffset now = Time.GetUtcNow();
        Func<IdTokenSpec, IdTokenSpec> change = bad switch
        {
            BadIdToken.WrongNonce => token => token with { Nonce = "a-nonce-from-another-sign-in" },
            BadIdToken.SignedByForeignKey => token => token with { SigningKey = FakeOidcProvider.ForeignKey() },
            // Past the 1-minute clock skew.
            BadIdToken.Expired => token => token with { IssuedAt = now.AddHours(-1), Expires = now.AddMinutes(-2) },
            BadIdToken.WrongAudience => token => token with { Audience = "someone-elses-client-id" },
            BadIdToken.WrongIssuer => token => token with { Issuer = "https://evil.example" },
            _ => throw new ArgumentOutOfRangeException(nameof(bad)),
        };

        using HttpResponseMessage response = await FinishAsync(await StartSignInAsync(), change);

        IReadOnlyDictionary<string, string> query = ReturnedTo(response);
        query["error"].ShouldBe("external_login_failed");
        query.ContainsKey("code").ShouldBeFalse();
        (await UserCountAsync()).ShouldBe(0);
        (await AuditCountAsync("identity.external_login", AuditOutcome.Failure)).ShouldBe(1);

        // The code itself was fine (PKCE passed at the token endpoint): it was the ID token that failed, for this reason.
        Oidc.WasRedeemedWithValidPkce(_lastCode!).ShouldBeTrue();
        Factory.Logs.Events.ShouldContain(log => log.RenderMessage(null).Contains(expectedError, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Email_not_verified_by_google_is_rejected_and_creates_no_user()
    {
        using HttpResponseMessage response = await FinishAsync(await StartSignInAsync(), token => token with { EmailVerified = false });

        IReadOnlyDictionary<string, string> query = ReturnedTo(response);
        query["error"].ShouldBe("email_not_verified");
        query.ContainsKey("code").ShouldBeFalse();
        (await UserCountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_tampered_state_is_rejected_before_the_code_is_redeemed()
    {
        Challenge challenge = await StartSignInAsync();
        string tampered = string.Concat(challenge.State.AsSpan(0, challenge.State.Length - 4), challenge.State.EndsWith("AAAA", StringComparison.Ordinal) ? "BBBB" : "AAAA");

        using HttpResponseMessage response = await FinishAsync(challenge, state: tampered);

        // The state can't be decrypted, so there is no trusted return URL to go back to: a plain 400.
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Headers.Location.ShouldBeNull();
        Oidc.WasRedeemedWithValidPkce(_lastCode!).ShouldBeFalse();
        (await UserCountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_state_from_another_browser_is_rejected()
    {
        // Login CSRF: the attacker's own state and code, replayed in the victim's browser, which lacks the
        // correlation cookie that was set in the attacker's.
        Challenge challenge = await StartSignInAsync();
        Dictionary<string, string> withoutCorrelation = challenge.Cookies
            .Where(cookie => !cookie.Key.StartsWith(".AspNetCore.Correlation.", StringComparison.Ordinal))
            .ToDictionary();

        using HttpResponseMessage response = await FinishAsync(challenge, cookies: withoutCorrelation);

        ReturnedTo(response)["error"].ShouldBe("external_login_failed");
        Oidc.WasRedeemedWithValidPkce(_lastCode!).ShouldBeFalse();
        (await UserCountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_code_issued_for_another_pkce_challenge_is_refused()
    {
        // Code interception: the code was issued for someone else's code_challenge, so the verifier this server holds
        // doesn't match it, and the token endpoint refuses to redeem it.
        Challenge challenge = await StartSignInAsync();
        Dictionary<string, string> query = new(challenge.Query, StringComparer.Ordinal)
        {
            ["code_challenge"] = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
        };

        using HttpResponseMessage response = await FinishAsync(challenge with { Query = query });

        ReturnedTo(response)["error"].ShouldBe("external_login_failed");
        Oidc.TokenErrors.ShouldContain("code_verifier does not match code_challenge");
        (await UserCountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Callback_without_the_external_cookie_is_400()
    {
        using HttpResponseMessage response = await GetWithCookiesAsync(CompletionPath, new Dictionary<string, string>());

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("identity.external_sign_in_expired");
    }

    // ---- The one-time code ----

    [Fact]
    public async Task Exchange_code_works_only_once()
    {
        string code = await SignInForCodeAsync();
        await ExchangeForTokensAsync(code);

        using HttpResponseMessage second = await ExchangeAsync(code);

        second.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(second)).ShouldBe("identity.invalid_exchange_code");
    }

    [Fact]
    public async Task Exchange_code_expires_after_60_seconds()
    {
        string code = await SignInForCodeAsync();
        Time.Advance(TimeSpan.FromSeconds(60));

        using HttpResponseMessage response = await ExchangeAsync(code);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Exchange_code_still_works_just_before_it_expires()
    {
        string code = await SignInForCodeAsync();
        Time.Advance(TimeSpan.FromSeconds(59));

        await ExchangeForTokensAsync(code);
    }

    [Theory]
    [InlineData("not-a-code")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // the right shape, but never issued
    public async Task Exchange_with_an_unknown_code_is_401(string code)
    {
        using HttpResponseMessage response = await ExchangeAsync(code);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_exchange_code");
    }

    [Fact]
    public async Task Exchange_with_an_empty_code_is_400()
    {
        using HttpResponseMessage response = await ExchangeAsync("");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Exchange_in_cookie_mode_sets_the_session_cookies()
    {
        string code = await SignInForCodeAsync();

        using HttpResponseMessage response = await HttpsClient.PostAsJsonAsync(
            new Uri("/api/v1/identity/external/exchange?mode=cookie", UriKind.Relative), new { code }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        CookiesFrom(response).Keys.ShouldContain("__Host-access");
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldNotContain("accessToken");
    }

    // ---- Linking ----

    [Fact]
    public async Task Link_adds_google_to_the_signed_in_user_who_can_then_sign_in_with_it()
    {
        Guid userId = await RegisterConfirmedAsync(LocalEmail);
        AuthTokens local = await LoginForTokensAsync(LocalEmail);

        using HttpResponseMessage linked = await FinishAsync(await StartLinkAsync(local.AccessToken));

        ReturnedTo(linked)["linked"].ShouldBe("google");
        (await GoogleLoginOwnerAsync(GoogleSubject)).ShouldBe(userId);

        AuthTokens viaGoogle = await ExchangeForTokensAsync(await SignInForCodeAsync());
        new JsonWebToken(viaGoogle.AccessToken).Subject.ShouldBe(userId.ToString("D"));
        (await UserCountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Link_refuses_a_google_account_that_belongs_to_another_user()
    {
        await SignInForCodeAsync(); // creates the Google user
        Guid googleUser = await GoogleLoginOwnerAsync(GoogleSubject);
        await RegisterConfirmedAsync(LocalEmail);
        AuthTokens local = await LoginForTokensAsync(LocalEmail);

        using HttpResponseMessage response = await FinishAsync(await StartLinkAsync(local.AccessToken));

        ReturnedTo(response)["error"].ShouldBe("already_linked");
        (await GoogleLoginOwnerAsync(GoogleSubject)).ShouldBe(googleUser);
    }

    [Fact]
    public async Task Link_requires_a_signed_in_user()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "/api/v1/identity/external/google/link", accessToken: null, new { returnUrl = ReturnUrl });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Link_refuses_a_return_url_not_on_the_allow_list()
    {
        await RegisterConfirmedAsync(LocalEmail);
        AuthTokens local = await LoginForTokensAsync(LocalEmail);

        using HttpResponseMessage response = await SendAsync(
            HttpMethod.Post, "/api/v1/identity/external/google/link", local.AccessToken, new { returnUrl = "https://evil.example/auth/google" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_return_url");
    }

    // ---- Unlinking and the last-method guard ----

    [Fact]
    public async Task Unlink_removes_google_when_a_password_remains()
    {
        await RegisterConfirmedAsync(LocalEmail);
        AuthTokens local = await LoginForTokensAsync(LocalEmail);
        using (await FinishAsync(await StartLinkAsync(local.AccessToken)))
        {
        }

        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, "/api/v1/identity/logins/google", local.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await GoogleLoginCountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Unlink_the_last_sign_in_method_is_409()
    {
        AuthTokens google = await ExchangeForTokensAsync(await SignInForCodeAsync());

        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, "/api/v1/identity/logins/google", google.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(response)).ShouldBe("identity.last_sign_in_method");
        (await GoogleLoginCountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Unlink_without_a_linked_google_account_is_404()
    {
        await RegisterConfirmedAsync(LocalEmail);
        AuthTokens local = await LoginForTokensAsync(LocalEmail);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, "/api/v1/identity/logins/google", local.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---- Setting a password ----

    [Fact]
    public async Task A_google_user_can_set_a_password_then_unlink_and_sign_in_with_it()
    {
        AuthTokens google = await ExchangeForTokensAsync(await SignInForCodeAsync());

        (await StatusOf(SendAsync(HttpMethod.Post, "/api/v1/identity/password", google.AccessToken, new { newPassword = Password })))
            .ShouldBe(HttpStatusCode.NoContent);
        (await StatusOf(SendAsync(HttpMethod.Delete, "/api/v1/identity/logins/google", google.AccessToken)))
            .ShouldBe(HttpStatusCode.NoContent);

        await LoginForTokensAsync(GoogleEmail, Password);
    }

    [Fact]
    public async Task Set_password_when_one_exists_is_409()
    {
        await RegisterConfirmedAsync(LocalEmail);
        AuthTokens local = await LoginForTokensAsync(LocalEmail);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "/api/v1/identity/password", local.AccessToken, new { newPassword = NewPassword });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(response)).ShouldBe("identity.password_already_set");
        await LoginForTokensAsync(LocalEmail, Password); // unchanged
    }

    [Fact]
    public async Task Set_password_checks_the_password_rules()
    {
        AuthTokens google = await ExchangeForTokensAsync(await SignInForCodeAsync());

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "/api/v1/identity/password", google.AccessToken, new { newPassword = "aaaaaaaaaaaa" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("identity.weak_password");
    }

    [Theory]
    [InlineData("DELETE", "/api/v1/identity/logins/google")]
    [InlineData("POST", "/api/v1/identity/password")]
    public async Task Account_endpoints_require_a_signed_in_user(string method, string path)
    {
        using HttpResponseMessage response = await SendAsync(new HttpMethod(method), path, accessToken: null, new { newPassword = Password });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // ---- Startup guard ----

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public void The_fake_metadata_address_stops_startup_outside_Testing(string environment)
    {
        using WebApplicationFactory<Program> factory = Factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment));

        Exception error = Should.Throw<Exception>(() => factory.CreateClient());

        FlattenMessages(error).ShouldContain("MetadataAddress is a test-only setting");
    }

    // ---- The browser ----

    private sealed record Challenge(Uri Location, IReadOnlyDictionary<string, string> Query, IReadOnlyDictionary<string, string> Cookies)
    {
        public string State => Query["state"];

        public string Nonce => Query["nonce"];

        public string CodeChallenge => Query["code_challenge"];

        public string RedirectUri => Query["redirect_uri"];
    }

    private Task<HttpResponseMessage> GetChallengeAsync(string returnUrl) =>
        Browser.GetAsync(new Uri($"{ChallengePath}?returnUrl={Uri.EscapeDataString(returnUrl)}", UriKind.Relative), CancellationToken);

    private async Task<Challenge> StartSignInAsync()
    {
        using HttpResponseMessage response = await GetChallengeAsync(ReturnUrl);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return ChallengeFrom(response.Headers.Location.ShouldNotBeNull(), CookiesFrom(response));
    }

    private async Task<Challenge> StartLinkAsync(string accessToken)
    {
        using HttpResponseMessage response = await SendAsync(
            HttpMethod.Post, "/api/v1/identity/external/google/link", accessToken, new { returnUrl = ReturnUrl }, Browser);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Location.ShouldBeNull();

        JsonNode body = (await response.Content.ReadFromJsonAsync<JsonNode>(CancellationToken)).ShouldNotBeNull();
        return ChallengeFrom(new Uri(body["authorizationUrl"]!.GetValue<string>()), CookiesFrom(response));
    }

    private static Challenge ChallengeFrom(Uri location, IReadOnlyDictionary<string, string> cookies) =>
        new(location, Query(location), cookies);

    private static Dictionary<string, string> Query(Uri url) =>
        QueryHelpers.ParseQuery(url.Query).ToDictionary(parameter => parameter.Key, parameter => parameter.Value.ToString(), StringComparer.Ordinal);

    /// <summary>A valid ID token for this challenge: right issuer, audience, nonce, a verified email, valid for an hour.</summary>
    private IdTokenSpec ValidIdToken(Challenge challenge) => new(
        FakeOidcProvider.Issuer,
        FakeOidcProvider.ClientId,
        GoogleSubject,
        GoogleEmail,
        EmailVerified: true,
        challenge.Nonce,
        Time.GetUtcNow(),
        Time.GetUtcNow().AddHours(1));

    /// <summary>
    /// Google's part, then the browser's: the fake issues a code for the (possibly changed) ID token; the browser
    /// brings code and state back to /signin-oidc with its cookies, and, if that succeeded, follows the redirect to
    /// the callback with the External cookie it just got. Returns the last response.
    /// </summary>
    private async Task<HttpResponseMessage> FinishAsync(
        Challenge challenge,
        Func<IdTokenSpec, IdTokenSpec>? changeToken = null,
        string? state = null,
        IReadOnlyDictionary<string, string>? cookies = null)
    {
        IdTokenSpec token = ValidIdToken(challenge);
        token = changeToken?.Invoke(token) ?? token;
        _lastCode = Oidc.Authorize(challenge.CodeChallenge, challenge.RedirectUri, Oidc.CreateIdToken(token));

        HttpResponseMessage atSignInOidc = await GetWithCookiesAsync(
            $"/signin-oidc?code={Uri.EscapeDataString(_lastCode)}&state={Uri.EscapeDataString(state ?? challenge.State)}",
            cookies ?? challenge.Cookies);
        if (atSignInOidc.StatusCode != HttpStatusCode.Redirect || atSignInOidc.Headers.Location?.OriginalString != CompletionPath)
        {
            return atSignInOidc;
        }

        IReadOnlyDictionary<string, string> external = CookiesFrom(atSignInOidc);
        atSignInOidc.Dispose();
        external.Keys.ShouldContain("__Host-external");
        return await GetWithCookiesAsync(CompletionPath, external);
    }

    private async Task<string> SignInForCodeAsync()
    {
        using HttpResponseMessage response = await FinishAsync(await StartSignInAsync());
        string code = ReturnedTo(response)["code"];
        code.ShouldNotBeNullOrEmpty();
        return code;
    }

    /// <summary>The query of the final redirect back to the web app (which must be the allowed return URL).</summary>
    private static Dictionary<string, string> ReturnedTo(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        Uri location = response.Headers.Location.ShouldNotBeNull();
        location.GetLeftPart(UriPartial.Path).ShouldBe(ReturnUrl);
        return Query(location);
    }

    private async Task<HttpResponseMessage> GetWithCookiesAsync(string path, IReadOnlyDictionary<string, string> cookies)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", cookies.Select(cookie => $"{cookie.Key}={cookie.Value}")));
        }

        return await Browser.SendAsync(request, CancellationToken);
    }

    /// <summary>The cookies a response sets (name → value), ignoring deletions.</summary>
    private static Dictionary<string, string> CookiesFrom(HttpResponseMessage response)
    {
        Dictionary<string, string> cookies = new(StringComparer.Ordinal);
        if (!response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? headers))
        {
            return cookies;
        }

        foreach (string header in headers)
        {
            string pair = header.Split(';', 2)[0];
            int equals = pair.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0 && equals < pair.Length - 1)
            {
                cookies[pair[..equals]] = pair[(equals + 1)..];
            }
        }

        return cookies;
    }

    // ---- The Api ----

    private Task<HttpResponseMessage> ExchangeAsync(string code) => PostAsync("external/exchange", new { code });

    private async Task<AuthTokens> ExchangeForTokensAsync(string code)
    {
        using HttpResponseMessage response = await ExchangeAsync(code);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await TokensFromAsync(response);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? accessToken, object? body = null, HttpClient? client = null)
    {
        using HttpRequestMessage request = new(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return await (client ?? Client).SendAsync(request, CancellationToken);
    }

    // ---- The database ----

    private Task<long> UserCountAsync() => ScalarAsync<long>("SELECT count(*) FROM identity.users");

    private Task<long> GoogleLoginCountAsync() =>
        ScalarAsync<long>("SELECT count(*) FROM identity.user_logins WHERE login_provider = 'google'");

    private Task<Guid> GoogleLoginOwnerAsync(string subject) =>
        ScalarAsync<Guid>(
            "SELECT user_id FROM identity.user_logins WHERE login_provider = 'google' AND provider_key = @subject",
            ("subject", subject));

    private static string FlattenMessages(Exception error) => error switch
    {
        AggregateException aggregate => string.Join(" | ", aggregate.Flatten().InnerExceptions.Select(FlattenMessages)),
        OptionsValidationException options => string.Join(" | ", options.Failures),
        _ => error.Message + (error.InnerException is { } inner ? " | " + FlattenMessages(inner) : ""),
    };
}
