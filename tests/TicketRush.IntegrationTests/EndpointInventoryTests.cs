using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

/// <summary>
/// OWASP API5 (broken function level authorization) proof: walks every endpoint the Api maps and fails if one
/// says nothing about who may call it. The fallback policy would still demand a signed-in user, but an endpoint
/// meant to be public (or meant for admins only) must say so in code, where a reviewer sees it.
/// </summary>
public sealed class EndpointInventoryTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    [Theory]
    [InlineData("Testing")]      // like production
    [InlineData("Development")]  // adds the OpenAPI document and Scalar
    public void Every_endpoint_requires_authorization_or_is_explicitly_anonymous(string environment)
    {
        using WebApplicationFactory<Program> factory = Factory.WithWebHostBuilder(b => b.UseEnvironment(environment));

        IReadOnlyList<Endpoint> endpoints = factory.GetEndpoints();

        endpoints.ShouldNotBeEmpty();
        string[] undeclared = endpoints.Where(e => !e.DeclaresAccessRule()).Select(e => e.RoutePattern()).ToArray();
        undeclared.ShouldBeEmpty(
            "Each endpoint needs .RequireAuthorization(...) or .AllowAnonymous() with a comment saying why it is public.");
    }

    [Fact]
    public void Inventory_covers_module_and_probe_endpoints()
    {
        // Guards against the test passing vacuously because it looked at the wrong data source.
        string[] patterns = Factory.GetEndpoints().Select(e => e.RoutePattern()).ToArray();

        patterns.ShouldContain(p => p.EndsWith("/catalog/ping", StringComparison.Ordinal));
        patterns.ShouldContain(p => p.EndsWith("/identity/login", StringComparison.Ordinal));
        patterns.ShouldContain("/health");
        patterns.ShouldContain("/alive");
    }

    [Fact]
    public void Inventory_check_flags_an_endpoint_without_an_access_rule()
    {
        RouteEndpoint undeclared = new(_ => Task.CompletedTask, RoutePatternFactory.Parse("/x"), 0, EndpointMetadataCollection.Empty, "x");
        RouteEndpoint anonymous = new(_ => Task.CompletedTask, RoutePatternFactory.Parse("/x"), 0, new EndpointMetadataCollection(new AllowAnonymousAttribute()), "x");
        RouteEndpoint authorized = new(_ => Task.CompletedTask, RoutePatternFactory.Parse("/x"), 0, new EndpointMetadataCollection(new AuthorizeAttribute()), "x");

        undeclared.DeclaresAccessRule().ShouldBeFalse();
        anonymous.DeclaresAccessRule().ShouldBeTrue();
        authorized.DeclaresAccessRule().ShouldBeTrue();
    }
}
