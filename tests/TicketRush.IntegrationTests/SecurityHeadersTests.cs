using System.Net;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

public sealed class SecurityHeadersTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    private static readonly Uri PingUri = new("/api/v1/catalog/ping", UriKind.Relative);

    [Theory]
    [InlineData("/api/v1/catalog/ping", HttpStatusCode.OK)]
    [InlineData(TestPipelineStartupFilter.ProtectedPath, HttpStatusCode.Unauthorized)]
    [InlineData(TestPipelineStartupFilter.ThrowPath, HttpStatusCode.InternalServerError)] // the exception handler clears headers
    public async Task Security_headers_are_on_every_response(string path, HttpStatusCode expectedStatus)
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(expectedStatus);
        response.Headers.GetValues("X-Content-Type-Options").Single().ShouldBe("nosniff");
        response.Headers.GetValues("Referrer-Policy").Single().ShouldBe("no-referrer");
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldBe("frame-ancestors 'none'");
    }

    [Fact]
    public async Task Hsts_header_is_sent_over_https_outside_development()
    {
        // HSTS is never sent for localhost or over plain HTTP, so use an HTTPS base address with a real-looking host.
        using HttpClient client = Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://api.ticketrush.test") });

        using HttpResponseMessage response = await client.GetAsync(PingUri, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("Strict-Transport-Security").Single().ShouldBe("max-age=31536000");
    }

    [Fact]
    public async Task Hsts_header_is_not_sent_in_development()
    {
        using WebApplicationFactory<Program> development = Factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        using HttpClient client = development.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://api.ticketrush.test") });

        using HttpResponseMessage response = await client.GetAsync(PingUri, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains("Strict-Transport-Security").ShouldBeFalse();
    }

    [Fact]
    public async Task Server_header_is_not_sent()
    {
        // Kestrel adds the Server header, and TestServer never does, so this test runs on real Kestrel.
        Factory.UseKestrel(0);
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(PingUri, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Server.ShouldBeEmpty();
    }
}
