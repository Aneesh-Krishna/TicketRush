using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

public sealed class ApiDocsTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    private static readonly Uri OpenApiUri = new("/openapi/v1.json", UriKind.Relative);

    [Fact]
    public async Task OpenApi_v1_document_has_versioned_paths()
    {
        using JsonDocument document = await GetDevelopmentOpenApiDocumentAsync();

        JsonElement paths = document.RootElement.GetProperty("paths");
        paths.TryGetProperty("/api/v1/catalog/ping", out _).ShouldBeTrue();
        paths.TryGetProperty("/api/v1/identity/login", out _).ShouldBeTrue();
        paths.EnumerateObject().ShouldNotContain(p => p.Name.Contains("{version", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OpenApi_v1_document_declares_bearer_security_scheme()
    {
        using JsonDocument document = await GetDevelopmentOpenApiDocumentAsync();

        JsonElement bearer = document.RootElement.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        bearer.GetProperty("type").GetString().ShouldBe("http");
        bearer.GetProperty("scheme").GetString().ShouldBe("bearer");
        bearer.GetProperty("bearerFormat").GetString().ShouldBe("JWT");
    }

    [Fact]
    public async Task OpenApi_anonymous_operation_has_no_security_requirement()
    {
        using JsonDocument document = await GetDevelopmentOpenApiDocumentAsync();

        JsonElement ping = document.RootElement.GetProperty("paths").GetProperty("/api/v1/catalog/ping").GetProperty("get");
        ping.TryGetProperty("security", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Scalar_is_served_in_development()
    {
        using WebApplicationFactory<Program> development = Factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        using HttpClient client = development.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/scalar/v1", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void Api_docs_are_not_mapped_outside_development()
    {
        // "Testing" environment, like production: the routes don't exist at all.
        string[] patterns = Factory.GetEndpoints().Select(e => e.RoutePattern()).ToArray();

        patterns.ShouldNotContain(p => p.StartsWith("/openapi", StringComparison.Ordinal));
        patterns.ShouldNotContain(p => p.StartsWith("/scalar", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/scalar/v1")]
    public async Task Api_docs_are_not_served_outside_development(string path)
    {
        using HttpClient client = Factory.CreateClient(); // "Testing" environment, like production

        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), CancellationToken);

        // No route matches, and the authorization fallback policy answers unmatched anonymous requests with 401
        // (it used to be 404 before the security baseline). Either way, no document.
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    private async Task<JsonDocument> GetDevelopmentOpenApiDocumentAsync()
    {
        using WebApplicationFactory<Program> development = Factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        using HttpClient client = development.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(OpenApiUri, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
    }
}
