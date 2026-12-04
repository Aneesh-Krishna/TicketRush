using System.Net;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

public sealed class HealthEndpointTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    [Fact]
    public async Task Health_endpoint_returns_healthy()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/health", UriKind.Relative), CancellationToken);

        // /health runs every registered check, including Aspire's Npgsql check against the test container,
        // so this also proves the connection string override reached the Api.
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Healthy");
    }
}
