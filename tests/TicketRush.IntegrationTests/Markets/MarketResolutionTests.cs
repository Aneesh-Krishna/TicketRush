using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using TicketRush.BuildingBlocks.Markets;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Markets;

// Which market a request runs in: the X-Market header, else the host map, else 400 (ADR-0011).
public sealed class MarketResolutionTests(PostgresFixture postgres) : IntegrationTest(postgres, new Dictionary<string, string?>
{
    [$"{MarketResolutionOptions.SectionName}:Hosts:{UkHost}"] = "UK",
})
{
    private const string UkHost = "uk.ticketrush.test";
    private static readonly Uri MarketUri = new(TestPipelineStartupFilter.MarketPath, UriKind.Relative);

    [Theory]
    [InlineData("IN", "IN INR")]
    [InlineData("UK", "UK GBP")]
    [InlineData("US", "US USD")]
    public async Task X_Market_header_selects_market_and_its_settings(string market, string expected)
    {
        using HttpClient client = ClientWithoutMarket();

        string body = await GetMarketAsync(client, market);

        body.ShouldBe(expected);
    }

    [Fact]
    public async Task X_Market_header_is_case_insensitive()
    {
        using HttpClient client = ClientWithoutMarket();

        string body = await GetMarketAsync(client, "uk");

        body.ShouldBe("UK GBP");
    }

    [Fact]
    public async Task Host_map_selects_market_when_header_is_missing()
    {
        using HttpClient client = ClientWithoutMarket();

        string body = await client.GetStringAsync(new Uri($"http://{UkHost}{TestPipelineStartupFilter.MarketPath}"), CancellationToken);

        body.ShouldBe("UK GBP");
    }

    [Fact]
    public async Task X_Market_header_wins_over_host_map()
    {
        using HttpClient client = ClientWithoutMarket();
        using HttpRequestMessage request = new(HttpMethod.Get, new Uri($"http://{UkHost}{TestPipelineStartupFilter.MarketPath}"));
        request.Headers.Add(MarketResolutionOptions.HeaderName, "US");

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);

        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("US USD");
    }

    [Fact]
    public async Task Resolved_response_varies_by_X_Market()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(MarketUri, CancellationToken);

        response.Headers.Vary.ShouldContain(MarketResolutionOptions.HeaderName);
    }

    [Theory]
    [InlineData("XX")]      // well-formed, not configured
    [InlineData("IND")]     // too long
    [InlineData("I1")]      // not letters
    [InlineData("IN,UK")]   // a list in one value
    public async Task Unknown_market_returns_400_problem_details(string market)
    {
        using HttpClient client = ClientWithoutMarket();
        using HttpRequestMessage request = new(HttpMethod.Get, MarketUri);
        request.Headers.TryAddWithoutValidation(MarketResolutionOptions.HeaderName, market);

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);

        await ShouldBeMarketProblemAsync(response, "Unknown market.");
    }

    [Fact]
    public async Task Unknown_market_does_not_fall_back_to_host_map()
    {
        using HttpClient client = ClientWithoutMarket();
        using HttpRequestMessage request = new(HttpMethod.Get, new Uri($"http://{UkHost}{TestPipelineStartupFilter.MarketPath}"));
        request.Headers.Add(MarketResolutionOptions.HeaderName, "XX");

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Two_X_Market_headers_return_400()
    {
        using HttpClient client = ClientWithoutMarket();
        using HttpRequestMessage request = new(HttpMethod.Get, MarketUri);
        request.Headers.Add(MarketResolutionOptions.HeaderName, ["IN", "UK"]);

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Missing_market_returns_400_problem_details()
    {
        using HttpClient client = ClientWithoutMarket();

        using HttpResponseMessage response = await client.GetAsync(MarketUri, CancellationToken);

        await ShouldBeMarketProblemAsync(response, "Market required.");
    }

    [Fact]
    public async Task Empty_X_Market_header_counts_as_missing()
    {
        // An empty header value never reaches the Api as a value, so it is the same as not sending one.
        using HttpClient client = ClientWithoutMarket();
        using HttpRequestMessage request = new(HttpMethod.Get, MarketUri);
        request.Headers.TryAddWithoutValidation(MarketResolutionOptions.HeaderName, "");

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);

        await ShouldBeMarketProblemAsync(response, "Market required.");
    }

    [Fact]
    public async Task Missing_market_on_a_module_endpoint_returns_400()
    {
        using HttpClient client = ClientWithoutMarket();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/v1/catalog/ping", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Missing_market_is_checked_before_authorization()
    {
        // No token and no market: the market is reported first, and nothing about the endpoint's auth leaks.
        using HttpClient client = ClientWithoutMarket();

        using HttpResponseMessage response = await client.GetAsync(new Uri(TestPipelineStartupFilter.ProtectedPath, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Unmatched_route_is_not_turned_into_a_market_error()
    {
        // A route that doesn't exist answers as it did before markets: 401 for an anonymous caller (the fallback
        // policy can't tell a missing route from a protected one, see ApiVersioningTests), 404 once signed in.
        using HttpClient client = ClientWithoutMarket();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/v1/catalog/no-such-route", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/alive")]
    public async Task Health_probes_need_no_market(string path)
    {
        using HttpClient client = Factory.CreateManagementClient();
        client.DefaultRequestHeaders.Remove(MarketResolutionOptions.HeaderName);

        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/scalar/v1")]
    public async Task Api_docs_need_no_market(string path)
    {
        using WebApplicationFactory<Program> development = Factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        using HttpClient client = development.CreateClient();
        client.DefaultRequestHeaders.Remove(MarketResolutionOptions.HeaderName);

        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Cors_preflight_allows_X_Market_header()
    {
        using HttpClient client = ClientWithoutMarket();
        using HttpRequestMessage request = new(HttpMethod.Options, new Uri("/api/v1/catalog/ping", UriKind.Relative));
        request.Headers.Add("Origin", TicketRushApiFactory.AllowedOrigin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", MarketResolutionOptions.HeaderName);

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Headers.GetValues("Access-Control-Allow-Headers").Single()
            .ShouldContain(MarketResolutionOptions.HeaderName, Case.Insensitive);
    }

    private HttpClient ClientWithoutMarket()
    {
        HttpClient client = Factory.CreateClient();
        client.DefaultRequestHeaders.Remove(MarketResolutionOptions.HeaderName);
        return client;
    }

    private static async Task<string> GetMarketAsync(HttpClient client, string market)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, MarketUri);
        request.Headers.Add(MarketResolutionOptions.HeaderName, market);

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync(CancellationToken);
    }

    private static async Task ShouldBeMarketProblemAsync(HttpResponseMessage response, string title)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        problem.RootElement.GetProperty("status").GetInt32().ShouldBe(400);
        problem.RootElement.GetProperty("title").GetString().ShouldBe(title);
        problem.RootElement.GetProperty("detail").GetString().ShouldBe("Send one X-Market header with one of: IN, UK, US.");
        problem.RootElement.TryGetProperty("traceId", out _).ShouldBeTrue();
    }
}
