using System.Net;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

public sealed class ApiVersioningTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    [Theory]
    [InlineData("/api/v1/catalog/ping")]
    [InlineData("/api/v1/identity/ping")]
    public async Task Versioned_route_returns_ok_and_reports_supported_versions(string path)
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("api-supported-versions").Single().ShouldBe("1");
    }

    [Fact]
    public async Task Unsupported_version_returns_404_problem_details()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/v2/catalog/ping", UriKind.Relative), CancellationToken);

        // URL-segment versioning: an unknown version in the path is a route that doesn't exist.
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Unversioned_route_returns_404()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/catalog/ping", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
