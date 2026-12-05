using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using TicketRush.Api.Infrastructure.Security;
using TicketRush.BuildingBlocks.Http;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

// Each test has its own Api instance (see IntegrationTest), so the limiter's counters start at zero.
// Fixed windows are 60 s by default and every test finishes well inside one, so no test depends on timing.
public sealed class RateLimitingTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    // A real credential endpoint. The login is for an account that doesn't exist, so an allowed request gets 401.
    private const string AuthEndpoint = "/api/v1/identity/login";
    private const string OtherEndpoint = "/api/v1/catalog/ping";
    private const string ClientA = "203.0.113.10";
    private const string ClientB = "203.0.113.20";

    [Fact]
    public async Task Auth_policy_returns_429_once_the_permit_limit_is_used_up()
    {
        int limit = Factory.Services.GetRequiredService<IOptions<RateLimitingOptions>>().Value.AuthPermitLimit;
        using HttpClient client = Factory.CreateClient();

        for (int i = 0; i < limit; i++)
        {
            (await LoginAsync(client, ClientA)).ShouldBe(HttpStatusCode.Unauthorized);
        }

        using HttpResponseMessage rejected = await SendLoginAsync(client, ClientA);

        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        int.Parse(rejected.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Auth_policy_is_partitioned_by_client_ip()
    {
        using HttpClient client = await ExhaustAuthLimitAsync(ClientA);

        (await LoginAsync(client, ClientA)).ShouldBe(HttpStatusCode.TooManyRequests);
        (await LoginAsync(client, ClientB)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Auth_policy_does_not_limit_other_endpoints()
    {
        using HttpClient client = await ExhaustAuthLimitAsync(ClientA);

        (await GetAsync(client, OtherEndpoint, ClientA)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Otp_request_is_limited_per_client_ip()
    {
        int limit = Factory.Services.GetRequiredService<IOptions<RateLimitingOptions>>().Value.AuthPermitLimit;
        using HttpClient client = Factory.CreateClient();

        // A different email every time, so only the per-IP limit can be what stops the last request.
        for (int i = 0; i < limit; i++)
        {
            (await RequestOtpAsync(client, ClientA, $"user{i}@example.com")).ShouldBe(HttpStatusCode.Accepted);
        }

        (await RequestOtpAsync(client, ClientA, "another@example.com")).ShouldBe(HttpStatusCode.TooManyRequests);
        (await RequestOtpAsync(client, ClientB, "another@example.com")).ShouldBe(HttpStatusCode.Accepted);
    }

    [Fact]
    public void Identity_endpoints_use_the_auth_policy()
    {
        Endpoint[] identity = Factory.GetEndpoints().Where(e => e.RoutePattern().Contains("/identity", StringComparison.Ordinal)).ToArray();

        identity.ShouldNotBeEmpty();
        identity.ShouldAllBe(e => e.Metadata.GetMetadata<EnableRateLimitingAttribute>()!.PolicyName == RateLimitPolicies.Auth);
    }

    [Fact]
    public async Task Global_limiter_returns_429_on_any_endpoint_once_the_permit_limit_is_used_up()
    {
        await using TicketRushApiFactory factory = CreateFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "3",
        });
        using HttpClient client = factory.CreateClient();

        for (int i = 0; i < 3; i++)
        {
            (await GetAsync(client, OtherEndpoint, ClientA)).ShouldBe(HttpStatusCode.OK);
        }

        (await GetAsync(client, OtherEndpoint, ClientA)).ShouldBe(HttpStatusCode.TooManyRequests);
        (await GetAsync(client, OtherEndpoint, ClientB)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Health_probes_are_never_rate_limited()
    {
        await using TicketRushApiFactory factory = CreateFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "1",
        });
        using HttpClient client = factory.CreateManagementClient();

        for (int i = 0; i < 3; i++)
        {
            (await GetAsync(client, "/alive", ClientA)).ShouldBe(HttpStatusCode.OK);
        }
    }

    [Theory]
    [InlineData("RateLimiting:AuthPermitLimit", "0")]
    [InlineData("RateLimiting:GlobalPermitLimit", "-1")]
    [InlineData("RateLimiting:AuthWindowSeconds", "0")]
    public async Task Invalid_limit_fails_at_startup(string key, string value)
    {
        await using TicketRushApiFactory factory = CreateFactory(new Dictionary<string, string?> { [key] = value });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain(key.Split(':')[1]);
    }

    private async Task<HttpClient> ExhaustAuthLimitAsync(string clientIp)
    {
        int limit = Factory.Services.GetRequiredService<IOptions<RateLimitingOptions>>().Value.AuthPermitLimit;
        HttpClient client = Factory.CreateClient();

        for (int i = 0; i < limit; i++)
        {
            (await LoginAsync(client, clientIp)).ShouldBe(HttpStatusCode.Unauthorized);
        }

        return client;
    }

    private async Task<HttpStatusCode> GetAsync(HttpClient client, string path, string clientIp)
    {
        using HttpResponseMessage response = await SendAsync(client, path, clientIp);
        return response.StatusCode;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, string clientIp)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Add(TestPipelineStartupFilter.RemoteIpHeader, clientIp);
        return await client.SendAsync(request, CancellationToken);
    }

    private async Task<HttpStatusCode> RequestOtpAsync(HttpClient client, string clientIp, string email)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri("/api/v1/identity/otp/request", UriKind.Relative))
        {
            Content = JsonContent.Create(new { email }),
        };
        request.Headers.Add(TestPipelineStartupFilter.RemoteIpHeader, clientIp);
        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);
        return response.StatusCode;
    }

    private async Task<HttpStatusCode> LoginAsync(HttpClient client, string clientIp)
    {
        using HttpResponseMessage response = await SendLoginAsync(client, clientIp);
        return response.StatusCode;
    }

    private async Task<HttpResponseMessage> SendLoginAsync(HttpClient client, string clientIp)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri(AuthEndpoint, UriKind.Relative))
        {
            Content = JsonContent.Create(new { email = "nobody@example.com", password = "not-the-password" }),
        };
        request.Headers.Add(TestPipelineStartupFilter.RemoteIpHeader, clientIp);
        return await client.SendAsync(request, CancellationToken);
    }
}
