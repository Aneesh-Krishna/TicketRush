using System.Net;

using Microsoft.Extensions.Options;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

public sealed class CorsTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    private const string DisallowedOrigin = "https://evil.example";
    private static readonly Uri PingUri = new("/api/v1/catalog/ping", UriKind.Relative);

    [Fact]
    public async Task Allowed_origin_gets_cors_headers()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await SendWithOriginAsync(client, HttpMethod.Get, TicketRushApiFactory.AllowedOrigin);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("Access-Control-Allow-Origin").Single().ShouldBe(TicketRushApiFactory.AllowedOrigin);
        response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse(); // bearer tokens, not cookies
    }

    [Fact]
    public async Task Disallowed_origin_gets_no_cors_headers()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await SendWithOriginAsync(client, HttpMethod.Get, DisallowedOrigin);

        // CORS doesn't block on the server (the request still runs); without the headers the browser refuses to
        // give the response to the other site's script.
        response.Headers.ShouldNotContain(h => h.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Preflight_from_allowed_origin_is_answered_without_a_token()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await SendWithOriginAsync(client, HttpMethod.Options, TicketRushApiFactory.AllowedOrigin, preflightFor: HttpMethod.Post);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent); // not 401: preflights never carry credentials
        response.Headers.GetValues("Access-Control-Allow-Origin").Single().ShouldBe(TicketRushApiFactory.AllowedOrigin);
        response.Headers.GetValues("Access-Control-Allow-Methods").Single().ShouldContain("POST");
    }

    [Fact]
    public async Task Preflight_from_disallowed_origin_gets_no_cors_headers()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await SendWithOriginAsync(client, HttpMethod.Options, DisallowedOrigin, preflightFor: HttpMethod.Post);

        response.Headers.ShouldNotContain(h => h.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task No_allowed_origins_means_no_cross_origin_access()
    {
        await using TicketRushApiFactory factory = CreateFactory(new Dictionary<string, string?>
        {
            ["Cors:AllowedOrigins:0"] = null,
        });
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendWithOriginAsync(client, HttpMethod.Get, TicketRushApiFactory.AllowedOrigin);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }

    [Theory]
    [InlineData("*", "Wildcards are not allowed")]
    [InlineData("https://*.ticketrush.test", "Wildcards are not allowed")]
    [InlineData("", "is empty")]
    [InlineData("   ", "is empty")]
    [InlineData("https://app.ticketrush.test/", "must be an http(s) origin")]
    [InlineData("https://app.ticketrush.test/path", "must be an http(s) origin")]
    [InlineData("app.ticketrush.test", "must be an http(s) origin")]
    [InlineData("ftp://app.ticketrush.test", "must be an http(s) origin")]
    public async Task Invalid_allowed_origin_fails_at_startup(string origin, string expectedMessage)
    {
        await using TicketRushApiFactory factory = CreateFactory(new Dictionary<string, string?>
        {
            ["Cors:AllowedOrigins:0"] = origin,
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("Cors:AllowedOrigins:0");
        error.Message.ShouldContain(expectedMessage);
    }

    private async Task<HttpResponseMessage> SendWithOriginAsync(HttpClient client, HttpMethod method, string origin, HttpMethod? preflightFor = null)
    {
        using HttpRequestMessage request = new(method, PingUri);
        request.Headers.Add("Origin", origin);
        if (preflightFor is not null)
        {
            request.Headers.Add("Access-Control-Request-Method", preflightFor.Method);
        }

        return await client.SendAsync(request, CancellationToken);
    }
}
