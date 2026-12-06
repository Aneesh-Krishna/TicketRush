using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Npgsql;

using TicketRush.BuildingBlocks.Markets;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Catalog;

/// <summary>
/// Base for the Catalog API tests. Callers are made with <see cref="TokenFor"/>: a real ES256 access token signed with
/// the test run's key, carrying a chosen <c>sub</c> and roles. That is all Catalog looks at (it never reads Identity's
/// users), so no account has to be registered. Rate limits are raised: one scenario makes dozens of requests, and
/// <see cref="PublicRateLimitTests"/> covers the public limit itself.
/// </summary>
public abstract class CatalogTest(PostgresFixture postgres, IReadOnlyDictionary<string, string?>? settings = null)
    : IntegrationTest(postgres, WithHighLimits(settings))
{
    public const string Events = "/api/v1/catalog/events";
    public const string Venues = "/api/v1/catalog/venues";

    private HttpClient? _client;

    protected PostgresFixture Postgres { get; } = postgres;

    protected HttpClient Client => _client ??= Factory.CreateClient();

    protected Guid AdminId { get; } = Guid.CreateVersion7();

    protected string Admin => TokenFor(AdminId, "Customer", "Admin");

    protected Guid OrganizerAId { get; } = Guid.CreateVersion7();

    protected Guid OrganizerBId { get; } = Guid.CreateVersion7();

    protected string OrganizerA => TokenFor(OrganizerAId, "Customer", "Organizer");

    protected string OrganizerB => TokenFor(OrganizerBId, "Customer", "Organizer");

    protected string Customer => TokenFor(Guid.CreateVersion7(), "Customer");

    /// <summary>"Now" on the Api's clock. Events must start after it.</summary>
    protected DateTimeOffset Now => Time.GetUtcNow();

    private static Dictionary<string, string?> WithHighLimits(IReadOnlyDictionary<string, string?>? settings)
    {
        Dictionary<string, string?> all = new(StringComparer.OrdinalIgnoreCase)
        {
            ["RateLimiting:GlobalPermitLimit"] = "10000",
            ["RateLimiting:PublicPermitLimit"] = "10000",
        };
        foreach ((string key, string? value) in settings ?? new Dictionary<string, string?>())
        {
            all[key] = value;
        }

        return all;
    }

    public override async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        await base.DisposeAsync();
    }

    /// <summary>A valid access token for <paramref name="sub"/> with <paramref name="roles"/>, issued "now" (fake clock).</summary>
    protected string TokenFor(Guid sub, params string[] roles) => TokenFor(sub, Time.GetUtcNow().UtcDateTime, roles);

    private static string TokenFor(Guid sub, DateTime issuedAt, params string[] roles)
    {
        using ECDsa key = ECDsa.Create();
        key.ImportFromPem(TicketRushApiFactory.JwtSigningKeyPem);
        ECDsaSecurityKey securityKey = new(key) { CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } };

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = TicketRushApiFactory.JwtIssuer,
            Audience = TicketRushApiFactory.JwtAudience,
            IssuedAt = issuedAt,
            NotBefore = issuedAt,
            Expires = issuedAt + TimeSpan.FromMinutes(10),
            SigningCredentials = new SigningCredentials(securityKey, SecurityAlgorithms.EcdsaSha256),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = sub.ToString(),
                ["jti"] = Guid.NewGuid().ToString("N"),
                ["role"] = roles,
                ["email_verified"] = true,
            },
        });
    }

    // ---- Requests ----

    /// <summary>Any request. <paramref name="token"/> null = anonymous; <paramref name="market"/> overrides X-Market.</summary>
    protected async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, string? token, object? body = null, string? ifMatch = null, string? market = null)
    {
        using HttpRequestMessage request = new(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = body is string raw
                ? new StringContent(raw, System.Text.Encoding.UTF8, "application/json")
                : JsonContent.Create(body);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (market is not null)
        {
            request.Headers.Remove(MarketResolutionOptions.HeaderName);
            request.Headers.Add(MarketResolutionOptions.HeaderName, market);
        }

        return await Client.SendAsync(request, CancellationToken);
    }

    protected static async Task<HttpStatusCode> StatusOf(Task<HttpResponseMessage> request)
    {
        using HttpResponseMessage response = await request;
        return response.StatusCode;
    }

    protected static string ETagOf(HttpResponseMessage response) =>
        response.Headers.ETag?.ToString() ?? throw new InvalidOperationException("The response has no ETag.");

    protected static async Task<JsonNode> JsonAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(CancellationToken))!;

    protected static async Task<string?> ErrorCodeAsync(HttpResponseMessage response) =>
        (await JsonAsync(response))["code"]?.GetValue<string>();

    /// <summary>
    /// A ProblemDetails body without its per-request parts, so two responses can be compared exactly: the trace and
    /// correlation ids, and <c>instance</c>, which only echoes the URL the caller sent.
    /// </summary>
    protected static async Task<string> ComparableBodyAsync(HttpResponseMessage response)
    {
        JsonObject json = (await JsonAsync(response)).AsObject();
        json.Remove("traceId");
        json.Remove("correlationId");
        json.Remove("instance");
        return json.ToJsonString();
    }

    // ---- Scenarios ----

    protected static object VenueBody(string name = "Grand Hall") => new
    {
        name,
        city = "Mumbai",
        addressLine = "1 Marine Drive",
        sections = new object[]
        {
            new { name = "Stalls", rows = new object[] { new { label = "A", seats = 10 }, new { label = "B", seats = 12 } } },
            new { name = "Balcony", rows = new object[] { new { label = "A", seats = 8 } } },
        },
    };

    /// <summary>A draft venue (created by an admin). Returns its id.</summary>
    protected async Task<Guid> CreateVenueAsync(string name = "Grand Hall", string? market = null)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Venues, Admin, VenueBody(name), market: market);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await JsonAsync(response))["id"]!.GetValue<Guid>();
    }

    /// <summary>A published venue and the ids of its sections (Stalls, Balcony).</summary>
    protected async Task<(Guid VenueId, Guid[] SectionIds)> CreatePublishedVenueAsync(string name = "Grand Hall", string? market = null)
    {
        Guid venueId = await CreateVenueAsync(name, market);
        (await StatusOf(SendAsync(HttpMethod.Post, $"{Venues}/{venueId}/publish", Admin, market: market))).ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage seatMap = await SendAsync(HttpMethod.Get, $"{Venues}/{venueId}/seat-map", null, market: market);
        seatMap.StatusCode.ShouldBe(HttpStatusCode.OK);
        Guid[] sections = [.. (await JsonAsync(seatMap))["sections"]!.AsArray().Select(section => section!["id"]!.GetValue<Guid>())];
        return (venueId, sections);
    }

    protected object EventBody(Guid venueId, string name = "Concert") => new
    {
        venueId,
        name,
        description = "An evening of music.",
        startsAt = Now.AddDays(30),
        endsAt = Now.AddDays(30).AddHours(3),
        timeZone = "Asia/Kolkata",
    };

    protected object UpdateBody(string name = "Renamed concert") => new
    {
        name,
        description = "Updated.",
        startsAt = Now.AddDays(31),
        endsAt = Now.AddDays(31).AddHours(2),
        timeZone = "Asia/Kolkata",
    };

    /// <summary>A draft event owned by <paramref name="token"/>'s user. Returns its id and ETag.</summary>
    protected async Task<(Guid Id, string ETag)> CreateEventAsync(string token, Guid venueId, string name = "Concert", string? market = null)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Events, token, EventBody(venueId, name), market: market);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return ((await JsonAsync(response))["id"]!.GetValue<Guid>(), ETagOf(response));
    }

    /// <summary>Adds a tier (must succeed). Returns the event's new ETag.</summary>
    protected async Task<string> AddTierAsync(string token, Guid eventId, Guid sectionId, string etag, decimal price = 1500m, string currency = "INR", string? market = null)
    {
        using HttpResponseMessage response = await SendAsync(
            HttpMethod.Post, $"{Events}/{eventId}/tiers", token, new { sectionId, name = "Standard", price, currency }, etag, market);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return ETagOf(response);
    }

    /// <summary>A published event (one tier) owned by <paramref name="token"/>'s user.</summary>
    protected async Task<Guid> CreatePublishedEventAsync(string token, Guid venueId, Guid sectionId, string name = "Concert", string? market = null, string currency = "INR")
    {
        (Guid id, string etag) = await CreateEventAsync(token, venueId, name, market);
        etag = await AddTierAsync(token, id, sectionId, etag, currency: currency, market: market);
        (await StatusOf(SendAsync(HttpMethod.Post, $"{Events}/{id}/publish", token, ifMatch: etag, market: market))).ShouldBe(HttpStatusCode.OK);
        return id;
    }

    // ---- The database, read directly (as the superuser, bypassing the Api and its filters) ----

    /// <summary>
    /// Everything about an event row that a write could change, xmin included (any UPDATE changes it), plus how many
    /// tiers it has. Null if the row is gone. Equal snapshots = nothing was written.
    /// </summary>
    protected async Task<string?> SnapshotEventAsync(Guid eventId)
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(Postgres.AdminConnectionString, CancellationToken);
        await using NpgsqlCommand command = new(
            """
            SELECT e.name || '|' || coalesce(e.description, '') || '|' || e.starts_at::text || '|' || e.status || '|'
                   || e.organizer_id::text || '|' || e.xmin::text || '|'
                   || (SELECT count(*) FROM catalog.pricing_tiers t WHERE t.event_id = e.id)::text
            FROM catalog.events e WHERE e.id = @id
            """,
            connection);
        command.Parameters.AddWithValue("id", eventId);
        return (string?)await command.ExecuteScalarAsync(CancellationToken);
    }

    protected async Task<long> CountAsync(string table)
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(Postgres.AdminConnectionString, CancellationToken);

        // The table name is one of our constants, never input: identifiers can't be parameters.
        await using NpgsqlCommand command = new($"SELECT count(*) FROM catalog.{table}", connection);
        return (long)(await command.ExecuteScalarAsync(CancellationToken))!;
    }
}
