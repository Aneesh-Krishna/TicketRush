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

    // URL-segment versioning: an unknown version or a missing one is a route that doesn't exist. Since the security
    // baseline, the authorization fallback policy covers unmatched requests too, so an anonymous caller gets 401
    // (it can't tell a missing route from a protected one); a signed-in caller would get the 404.
    // Phase 1 (JWT): add signed-in variants of these two tests that expect 404 problem details.
    [Fact]
    public async Task Unsupported_version_returns_401_problem_details_to_anonymous_caller()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/v2/catalog/ping", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Unversioned_route_returns_401_to_anonymous_caller()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/catalog/ping", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
