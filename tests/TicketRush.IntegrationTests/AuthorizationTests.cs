using System.Net;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

public sealed class AuthorizationTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    [Fact]
    public async Task Fallback_policy_requires_an_authenticated_user()
    {
        IAuthorizationPolicyProvider provider = Factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();

        AuthorizationPolicy? fallback = await provider.GetFallbackPolicyAsync();

        fallback.ShouldNotBeNull().Requirements.ShouldContain(r => r is DenyAnonymousAuthorizationRequirement);
    }

    [Fact]
    public async Task Endpoint_without_authorization_metadata_returns_401_problem_details_to_anonymous_caller()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri(TestPipelineStartupFilter.ProtectedPath, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldNotContain("secret");
    }

    [Fact]
    public async Task Anonymous_endpoint_is_reachable_without_a_token()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/v1/catalog/ping", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unknown_route_returns_401_to_anonymous_caller()
    {
        // The fallback policy also covers requests that match no endpoint, so an anonymous caller can't tell
        // a protected route from one that doesn't exist (no route enumeration). Signed-in callers get 404.
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/api/v1/does-not-exist", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
