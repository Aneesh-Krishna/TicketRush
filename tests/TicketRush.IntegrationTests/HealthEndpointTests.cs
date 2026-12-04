using System.Net;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

// The tests run in the "Testing" environment, which is not Development, so these cover the production rules:
// probes answer only on the management port (ADR 0004).
public sealed class HealthEndpointTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    [Fact]
    public async Task Health_endpoint_returns_healthy()
    {
        using HttpClient client = Factory.CreateManagementClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/health", UriKind.Relative), CancellationToken);

        // /health runs every registered check, including Aspire's Npgsql check against the test container,
        // so this also proves the connection string override reached the Api.
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Healthy");
    }

    [Fact]
    public async Task Alive_endpoint_returns_healthy_on_management_port()
    {
        using HttpClient client = Factory.CreateManagementClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/alive", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Healthy");
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/alive")]
    public async Task Probe_on_public_port_returns_404(string path)
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Probe_with_spoofed_host_header_on_public_port_returns_404()
    {
        // RequireHost("*:8081") would match this, because it trusts the Host header. We check the socket's port.
        using HttpClient client = Factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Get, new Uri("/health", UriKind.Relative));
        request.Headers.Host = $"localhost:{TicketRushApiFactory.ManagementPort}";

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
