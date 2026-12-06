using System.Net;

using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;

using TicketRush.IntegrationTests.Infrastructure;
using TicketRush.Modules.Catalog;
using TicketRush.Modules.Identity;

namespace TicketRush.IntegrationTests;

// The global limit is Kestrel's (KestrelServerOptions.Limits.MaxRequestBodySize). TestServer ignores it, so these
// tests run the Api on real Kestrel, on a free port.
// The client sends "Expect: 100-continue", as well-behaved clients do for large uploads: Kestrel checks the
// Content-Length against the limit before asking for the body, so an oversized body is never sent. Without it,
// Kestrel answers 413 and closes the connection with ~1 MB still unread in its socket buffer; the OS then resets
// the connection, and the client can see the reset before it reads the 413 (a flaky test). A chunked body over
// the limit has the same race, so it isn't tested here.
public sealed class RequestLimitsTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    private const int GlobalLimitBytes = 1024 * 1024;
    private static readonly Uri ReadBodyUri = new(TestPipelineStartupFilter.ReadBodyPath, UriKind.Relative);

    [Fact]
    public async Task Body_at_the_global_limit_is_accepted()
    {
        using HttpClient client = CreateKestrelClient();
        using ByteArrayContent body = new(new byte[GlobalLimitBytes]);

        using HttpResponseMessage response = await client.PostAsync(ReadBodyUri, body, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldBe(GlobalLimitBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Body_over_the_global_limit_returns_413_problem_details()
    {
        using HttpClient client = CreateKestrelClient();
        using ByteArrayContent body = new(new byte[GlobalLimitBytes + 1]);

        using HttpResponseMessage response = await client.PostAsync(ReadBodyUri, body, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Body_over_the_limit_is_logged_as_a_client_error_not_an_exception()
    {
        using HttpClient client = CreateKestrelClient();
        using ByteArrayContent body = new(new byte[GlobalLimitBytes + 1]);

        using HttpResponseMessage response = await client.PostAsync(ReadBodyUri, body, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        Factory.Logs.Events.ShouldNotContain(e => e.Level >= Serilog.Events.LogEventLevel.Error);
    }

    [Fact]
    public void Identity_endpoints_have_a_lower_body_limit()
    {
        Endpoint[] identity = IdentityEndpoints();

        identity.ShouldNotBeEmpty();
        identity.ShouldAllBe(e => e.Metadata.GetMetadata<IRequestSizeLimitMetadata>()!.MaxRequestBodySize == IdentityModule.MaxRequestBodySizeBytes);
        IdentityModule.MaxRequestBodySizeBytes.ShouldBeLessThan(GlobalLimitBytes);
    }

    [Fact]
    public void Catalog_event_endpoints_have_a_lower_body_limit()
    {
        // Events and tiers are a few short fields. (Venue creation carries a seat map and keeps the global limit.)
        Endpoint[] events = Factory.GetEndpoints().Where(e => e.RoutePattern().Contains("/catalog/events", StringComparison.Ordinal)).ToArray();

        events.ShouldNotBeEmpty();
        events.ShouldAllBe(e => e.Metadata.GetMetadata<IRequestSizeLimitMetadata>()!.MaxRequestBodySize == CatalogModule.MaxEventRequestBodySizeBytes);
        CatalogModule.MaxEventRequestBodySizeBytes.ShouldBeLessThan(GlobalLimitBytes);
    }

    private Endpoint[] IdentityEndpoints() =>
        Factory.GetEndpoints().Where(e => e.RoutePattern().Contains("/identity", StringComparison.Ordinal)).ToArray();

    private HttpClient CreateKestrelClient()
    {
        Factory.UseKestrel(0);
        Factory.StartServer();
        string address = Factory.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.First();

        // Long Expect100ContinueTimeout: by default the client gives up waiting after 1 s and sends the body anyway.
        HttpClient client = new(new SocketsHttpHandler { Expect100ContinueTimeout = TimeSpan.FromSeconds(30) }) { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.ExpectContinue = true;

        // Not built by the factory, so it doesn't get the factory's default X-Market. Without one, the Api answers 400
        // before it reads the body.
        client.DefaultRequestHeaders.Add(BuildingBlocks.Markets.MarketResolutionOptions.HeaderName, TicketRushApiFactory.DefaultMarket);
        return client;
    }
}
