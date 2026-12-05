using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Net.Http.Headers;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

/// <summary>
/// ?mode=cookie: tokens in HttpOnly cookies instead of the body, and antiforgery tokens for cookie-authenticated
/// state changes. Requests go through <see cref="IdentityTest.HttpsClient"/>, which keeps no cookies, so each test
/// reads Set-Cookie and sends Cookie headers itself, byte for byte what a browser would.
/// </summary>
public sealed class CookieModeTests(PostgresFixture postgres) : IdentityTest(postgres)
{
    private const string Email = "ada@example.com";
    private const string Identity = "/api/v1/identity";
    private const string AccessCookie = "__Host-access";
    private const string RefreshCookie = "__Secure-refresh";
    private const string AntiforgeryCookie = "__Host-antiforgery";
    private const string AntiforgeryHeader = "X-XSRF-TOKEN";

    // ---- Cookie flags ----

    [Fact]
    public async Task Login_in_cookie_mode_sets_the_access_cookie_with_exact_flags()
    {
        await RegisterConfirmedAsync(Email);

        using HttpResponseMessage response = await CookieLoginAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string value = CookieValue(response, AccessCookie);
        RawSetCookie(response, AccessCookie).ShouldBe($"{AccessCookie}={value}; max-age=600; path=/; secure; samesite=strict; httponly");
    }

    [Fact]
    public async Task Login_in_cookie_mode_sets_the_refresh_cookie_scoped_to_the_refresh_endpoint()
    {
        await RegisterConfirmedAsync(Email);

        using HttpResponseMessage response = await CookieLoginAsync();

        string value = CookieValue(response, RefreshCookie);
        RawSetCookie(response, RefreshCookie).ShouldBe(
            $"{RefreshCookie}={value}; max-age=1209600; path={Identity}/refresh; secure; samesite=strict; httponly");
    }

    [Fact]
    public async Task Login_in_cookie_mode_puts_no_token_in_the_body()
    {
        await RegisterConfirmedAsync(Email);

        using HttpResponseMessage response = await CookieLoginAsync();

        string body = await response.Content.ReadAsStringAsync(CancellationToken);
        JsonObject json = JsonNode.Parse(body)!.AsObject();
        json["tokenType"]!.GetValue<string>().ShouldBe("Cookie");
        json["expiresIn"]!.GetValue<int>().ShouldBe(600);
        json["refreshTokenExpiresAt"]!.GetValue<DateTimeOffset>().ShouldBe(TicketRushApiFactory.StartTime + TimeSpan.FromDays(14));
        json.ContainsKey("accessToken").ShouldBeFalse();
        json.ContainsKey("refreshToken").ShouldBeFalse();
        body.ShouldNotContain(CookieValue(response, AccessCookie));
        body.ShouldNotContain(CookieValue(response, RefreshCookie));
    }

    [Theory]
    [InlineData("")]
    [InlineData("?mode=body")]
    public async Task Login_in_body_mode_sets_no_cookies(string query)
    {
        await RegisterConfirmedAsync(Email);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"{Identity}/login{query}", new { email = Email, password = Password });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains(HeaderNames.SetCookie).ShouldBeFalse();
        (await TokensFromAsync(response)).AccessToken.ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("Cookie")]
    [InlineData("jwt")]
    [InlineData("1")]
    public async Task Login_with_an_unknown_mode_returns_400(string mode)
    {
        await RegisterConfirmedAsync(Email);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"{Identity}/login?mode={mode}", new { email = Email, password = Password });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Headers.Contains(HeaderNames.SetCookie).ShouldBeFalse();
    }

    [Fact]
    public async Task Failed_login_in_cookie_mode_sets_no_cookies()
    {
        await RegisterConfirmedAsync(Email);

        using HttpResponseMessage response = await CookieLoginAsync("the wrong password entirely");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.Contains(HeaderNames.SetCookie).ShouldBeFalse();
    }

    // ---- The access cookie authenticates ----

    [Fact]
    public async Task Access_cookie_authenticates_a_request()
    {
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();

        using HttpResponseMessage withCookie = await SendAsync(HttpMethod.Get, TestPipelineStartupFilter.ProtectedPath,
            cookies: Cookies((AccessCookie, CookieValue(login, AccessCookie))));
        using HttpResponseMessage withoutCookie = await SendAsync(HttpMethod.Get, TestPipelineStartupFilter.ProtectedPath);

        withCookie.StatusCode.ShouldBe(HttpStatusCode.OK);
        withoutCookie.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Authorization_header_wins_over_the_cookie()
    {
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();

        // A valid cookie doesn't rescue a bad header: the header is the only token looked at.
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, TestPipelineStartupFilter.ProtectedPath,
            cookies: Cookies((AccessCookie, CookieValue(login, AccessCookie))), bearer: "not-a-jwt");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Expired_access_cookie_is_refused()
    {
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();

        Time.Advance(TimeSpan.FromMinutes(11)); // 10-minute token + 30 s clock skew

        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, TestPipelineStartupFilter.ProtectedPath,
            cookies: Cookies((AccessCookie, CookieValue(login, AccessCookie))));
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // ---- Refresh in cookie mode ----

    [Fact]
    public async Task Refresh_in_cookie_mode_reads_the_refresh_cookie_and_rotates_both_cookies()
    {
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();

        // No body at all: the refresh token comes from the cookie only.
        using HttpResponseMessage refreshed = await SendAsync(HttpMethod.Post, $"{Identity}/refresh?mode=cookie",
            cookies: Cookies((RefreshCookie, CookieValue(login, RefreshCookie))));

        refreshed.StatusCode.ShouldBe(HttpStatusCode.OK);
        CookieValue(refreshed, AccessCookie).ShouldNotBe(CookieValue(login, AccessCookie));
        CookieValue(refreshed, RefreshCookie).ShouldNotBe(CookieValue(login, RefreshCookie));
        using HttpResponseMessage authenticated = await SendAsync(HttpMethod.Get, TestPipelineStartupFilter.ProtectedPath,
            cookies: Cookies((AccessCookie, CookieValue(refreshed, AccessCookie))));
        authenticated.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refresh_in_cookie_mode_ignores_a_token_in_the_body()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens bodyTokens = await LoginForTokensAsync(Email);

        // A valid refresh token, but in the body: cookie mode reads only the cookie, which is missing.
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"{Identity}/refresh?mode=cookie",
            body: new { refreshToken = bodyTokens.RefreshToken });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_refresh_token");
    }

    [Fact]
    public async Task Refresh_in_cookie_mode_reusing_a_rotated_cookie_returns_401_and_clears_both_cookies()
    {
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();
        string first = CookieValue(login, RefreshCookie);
        using HttpResponseMessage rotated = await SendAsync(HttpMethod.Post, $"{Identity}/refresh?mode=cookie", cookies: Cookies((RefreshCookie, first)));
        rotated.StatusCode.ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage reuse = await SendAsync(HttpMethod.Post, $"{Identity}/refresh?mode=cookie", cookies: Cookies((RefreshCookie, first)));

        reuse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        RawSetCookie(reuse, AccessCookie).ShouldBe($"{AccessCookie}=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/; secure; samesite=strict; httponly");
        RawSetCookie(reuse, RefreshCookie).ShouldBe($"{RefreshCookie}=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path={Identity}/refresh; secure; samesite=strict; httponly");
    }

    [Fact]
    public async Task Refresh_in_body_mode_without_a_body_returns_400()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"{Identity}/refresh");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---- Antiforgery ----

    [Fact]
    public async Task Cookie_authenticated_post_without_an_antiforgery_token_returns_400_and_changes_nothing()
    {
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();

        using HttpResponseMessage response = await CookieChangePasswordAsync(Cookies((AccessCookie, CookieValue(login, AccessCookie))), antiforgeryToken: null);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("antiforgery.invalid_token");
        (await StatusOf(LoginAsync(Email, Password))).ShouldBe(HttpStatusCode.OK); // password unchanged
    }

    [Fact]
    public async Task Cookie_authenticated_post_with_a_forged_antiforgery_token_returns_400()
    {
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();
        string access = CookieValue(login, AccessCookie);
        (string cookieToken, _) = await GetAntiforgeryAsync(access);

        using HttpResponseMessage response = await CookieChangePasswordAsync(
            Cookies((AccessCookie, access), (AntiforgeryCookie, cookieToken)), antiforgeryToken: "forged-token");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("antiforgery.invalid_token");
    }

    [Fact]
    public async Task Cookie_authenticated_post_with_a_valid_antiforgery_token_succeeds()
    {
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();
        string access = CookieValue(login, AccessCookie);
        (string cookieToken, string requestToken) = await GetAntiforgeryAsync(access);

        using HttpResponseMessage response = await CookieChangePasswordAsync(
            Cookies((AccessCookie, access), (AntiforgeryCookie, cookieToken)), requestToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Antiforgery_token_issued_to_another_user_is_rejected()
    {
        await RegisterConfirmedAsync(Email);
        await RegisterConfirmedAsync("mallory@example.com");
        using HttpResponseMessage victim = await CookieLoginAsync();
        using HttpResponseMessage attacker = await CookieLoginAsync(email: "mallory@example.com");
        (string cookieToken, string requestToken) = await GetAntiforgeryAsync(CookieValue(attacker, AccessCookie));

        using HttpResponseMessage response = await CookieChangePasswordAsync(
            Cookies((AccessCookie, CookieValue(victim, AccessCookie)), (AntiforgeryCookie, cookieToken)), requestToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Bearer_post_needs_no_antiforgery_token()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens tokens = await LoginForTokensAsync(Email);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"{Identity}/change-password",
            new { currentPassword = Password, newPassword = NewPassword }, bearer: tokens.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Anonymous_post_with_a_stale_cookie_needs_no_antiforgery_token()
    {
        // The cookie no longer authenticates anyone (expired), so the request isn't cookie-authenticated.
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();
        Time.Advance(TimeSpan.FromMinutes(11));

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"{Identity}/refresh?mode=cookie",
            cookies: Cookies((AccessCookie, CookieValue(login, AccessCookie)), (RefreshCookie, CookieValue(login, RefreshCookie))));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Antiforgery_endpoint_sets_a_host_prefixed_strict_httponly_cookie()
    {
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();

        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"{Identity}/antiforgery",
            cookies: Cookies((AccessCookie, CookieValue(login, AccessCookie))));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string value = CookieValue(response, AntiforgeryCookie);
        RawSetCookie(response, AntiforgeryCookie).ShouldBe($"{AntiforgeryCookie}={value}; path=/; secure; samesite=strict; httponly");
        JsonNode json = JsonNode.Parse(await response.Content.ReadAsStringAsync(CancellationToken))!;
        json["headerName"]!.GetValue<string>().ShouldBe(AntiforgeryHeader);
        json["requestToken"]!.GetValue<string>().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Antiforgery_endpoint_requires_a_signed_in_user()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"{Identity}/antiforgery");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Cookie_authenticated_post_over_plain_http_returns_400_not_500()
    {
        await RegisterConfirmedAsync(Email);
        using HttpResponseMessage login = await CookieLoginAsync();
        using HttpClient http = Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        using HttpRequestMessage request = new(HttpMethod.Post, new Uri($"{Identity}/change-password", UriKind.Relative))
        {
            Content = JsonContent.Create(new { currentPassword = Password, newPassword = NewPassword }),
        };
        request.Headers.Add(HeaderNames.Cookie, $"{AccessCookie}={CookieValue(login, AccessCookie)}");
        using HttpResponseMessage response = await http.SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("antiforgery.invalid_token");
    }

    // ---- Helpers ----

    private Task<HttpResponseMessage> CookieLoginAsync(string password = Password, string email = Email) =>
        SendAsync(HttpMethod.Post, $"{Identity}/login?mode=cookie", new { email, password });

    private Task<HttpResponseMessage> CookieChangePasswordAsync(string cookies, string? antiforgeryToken) =>
        SendAsync(HttpMethod.Post, $"{Identity}/change-password",
            new { currentPassword = Password, newPassword = NewPassword }, cookies, antiforgeryToken: antiforgeryToken);

    /// <summary>GET /antiforgery as the signed-in user: the antiforgery cookie's value and the request token.</summary>
    private async Task<(string CookieToken, string RequestToken)> GetAntiforgeryAsync(string accessCookie)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"{Identity}/antiforgery", cookies: Cookies((AccessCookie, accessCookie)));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode json = JsonNode.Parse(await response.Content.ReadAsStringAsync(CancellationToken))!;
        return (CookieValue(response, AntiforgeryCookie), json["requestToken"]!.GetValue<string>());
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body = null, string? cookies = null, string? bearer = null, string? antiforgeryToken = null)
    {
        using HttpRequestMessage request = new(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (cookies is not null)
        {
            request.Headers.Add(HeaderNames.Cookie, cookies);
        }

        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        if (antiforgeryToken is not null)
        {
            request.Headers.Add(AntiforgeryHeader, antiforgeryToken);
        }

        return await HttpsClient.SendAsync(request, CancellationToken);
    }

    private static string Cookies(params (string Name, string Value)[] cookies) =>
        string.Join("; ", cookies.Select(cookie => $"{cookie.Name}={cookie.Value}"));

    /// <summary>The one Set-Cookie header for <paramref name="name"/>, as sent.</summary>
    private static string RawSetCookie(HttpResponseMessage response, string name)
    {
        response.Headers.TryGetValues(HeaderNames.SetCookie, out IEnumerable<string>? values).ShouldBeTrue("no Set-Cookie header");
        return values!.Where(value => value.StartsWith(name + "=", StringComparison.Ordinal)).ShouldHaveSingleItem();
    }

    private static string CookieValue(HttpResponseMessage response, string name) =>
        SetCookieHeaderValue.Parse(RawSetCookie(response, name)).Value.ToString();
}
