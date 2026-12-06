using System.Net;
using System.Text.Json.Nodes;

using Npgsql;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Catalog;

/// <summary>Creating, editing (with If-Match), publishing and deleting events, by their owner.</summary>
public sealed class EventCrudTests(PostgresFixture postgres) : CatalogTest(postgres)
{
    // ---- Create ----

    [Fact]
    public async Task Create_returns_201_with_location_etag_and_a_draft()
    {
        (Guid venueId, _) = await CreatePublishedVenueAsync();

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Events, OrganizerA, EventBody(venueId));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        JsonNode body = await JsonAsync(response);
        Guid id = body["id"]!.GetValue<Guid>();
        response.Headers.Location!.OriginalString.ShouldBe($"{Events}/{id}");
        response.Headers.ETag.ShouldNotBeNull();
        response.Headers.ETag!.IsWeak.ShouldBeFalse();
        body["status"]!.GetValue<string>().ShouldBe("Draft");
        body["venueId"]!.GetValue<Guid>().ShouldBe(venueId);
    }

    [Fact]
    public async Task Create_ignores_fields_the_client_may_not_set()
    {
        // Mass assignment: the body tries to set the owner, status, market and id. None of them is in the request
        // DTO, so all are ignored: the caller owns it, it's a draft, in the request's market, with a fresh id.
        (Guid venueId, _) = await CreatePublishedVenueAsync();
        Guid chosenId = Guid.CreateVersion7();
        string body = $$"""
            {
              "venueId": "{{venueId}}", "name": "Concert", "startsAt": "{{Now.AddDays(30):O}}", "endsAt": "{{Now.AddDays(30).AddHours(2):O}}",
              "timeZone": "Asia/Kolkata",
              "id": "{{chosenId}}", "organizerId": "{{OrganizerBId}}", "status": "Published", "marketId": "UK", "version": 1
            }
            """;

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Events, OrganizerA, body);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        JsonNode json = await JsonAsync(response);
        Guid id = json["id"]!.GetValue<Guid>();
        id.ShouldNotBe(chosenId);
        json["status"]!.GetValue<string>().ShouldBe("Draft");
        (await ScalarAsync<Guid>("SELECT organizer_id FROM catalog.events WHERE id = @id", id)).ShouldBe(OrganizerAId);
        (await ScalarAsync<string>("SELECT market_id FROM catalog.events WHERE id = @id", id)).ShouldBe("IN");
    }

    [Fact]
    public async Task Create_without_time_zone_uses_the_markets()
    {
        (Guid venueId, _) = await CreatePublishedVenueAsync();
        object body = new { venueId, name = "Concert", startsAt = Now.AddDays(30), endsAt = Now.AddDays(30).AddHours(2) };

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Events, OrganizerA, body);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await JsonAsync(response))["timeZone"]!.GetValue<string>().ShouldBe("Asia/Kolkata");
    }

    [Fact]
    public async Task Create_stores_times_in_utc_whatever_offset_was_sent()
    {
        (Guid venueId, _) = await CreatePublishedVenueAsync();
        DateTimeOffset localStart = new(2026, 3, 1, 19, 30, 0, TimeSpan.FromHours(5.5)); // 14:00 UTC
        object body = new { venueId, name = "Concert", startsAt = localStart, endsAt = localStart.AddHours(2), timeZone = "Asia/Kolkata" };

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Events, OrganizerA, body);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        DateTimeOffset startsAt = (await JsonAsync(response))["startsAt"]!.GetValue<DateTimeOffset>();
        startsAt.Offset.ShouldBe(TimeSpan.Zero);
        startsAt.ShouldBe(localStart);
    }

    [Fact]
    public async Task Create_at_a_draft_venue_is_400()
    {
        Guid draftVenue = await CreateVenueAsync();

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Events, OrganizerA, EventBody(draftVenue));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.venue_unavailable");
    }

    [Fact]
    public async Task Create_at_an_unknown_venue_is_400()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Events, OrganizerA, EventBody(Guid.CreateVersion7()));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.venue_unavailable");
    }

    [Fact]
    public async Task Create_at_another_markets_venue_is_400()
    {
        (Guid ukVenue, _) = await CreatePublishedVenueAsync(market: "UK");

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Events, OrganizerA, EventBody(ukVenue)); // as IN

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.venue_unavailable");
    }

    [Fact]
    public async Task Create_by_a_customer_is_403_and_anonymous_is_401()
    {
        (Guid venueId, _) = await CreatePublishedVenueAsync();

        (await StatusOf(SendAsync(HttpMethod.Post, Events, Customer, EventBody(venueId)))).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusOf(SendAsync(HttpMethod.Post, Events, null, EventBody(venueId)))).ShouldBe(HttpStatusCode.Unauthorized);
        (await CountAsync("events")).ShouldBe(0);
    }

    [Fact]
    public async Task Create_with_invalid_fields_lists_each_one()
    {
        object body = new { venueId = Guid.Empty, name = "", startsAt = Now.AddDays(-1), endsAt = Now.AddDays(-2), timeZone = "Nowhere/Land" };

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Events, OrganizerA, body);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        JsonObject errors = (await JsonAsync(response))["errors"]!.AsObject();
        errors.Select(error => error.Key).ShouldBe(["VenueId", "Name", "StartsAt", "EndsAt", "TimeZone"], ignoreOrder: true);
        (await CountAsync("events")).ShouldBe(0);
    }

    // ---- Update ----

    [Fact]
    public async Task Update_with_the_current_etag_changes_the_event_and_returns_a_new_etag()
    {
        (Guid eventId, string etag) = await ArrangeDraftAsync();

        using HttpResponseMessage response = await SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, UpdateBody("Renamed"), etag);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await JsonAsync(response))["name"]!.GetValue<string>().ShouldBe("Renamed");
        string newETag = ETagOf(response);
        newETag.ShouldNotBe(etag);

        using HttpResponseMessage get = await SendAsync(HttpMethod.Get, $"{Events}/{eventId}", OrganizerA);
        ETagOf(get).ShouldBe(newETag);
        (await JsonAsync(get))["name"]!.GetValue<string>().ShouldBe("Renamed");
    }

    [Fact]
    public async Task Update_with_a_stale_etag_is_412_and_changes_nothing()
    {
        (Guid eventId, string staleETag) = await ArrangeDraftAsync();
        using (HttpResponseMessage first = await SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, UpdateBody("First edit"), staleETag))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        string? before = await SnapshotEventAsync(eventId);

        using HttpResponseMessage second = await SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, UpdateBody("Lost update"), staleETag);

        second.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        (await ErrorCodeAsync(second)).ShouldBe("concurrency.version_mismatch");
        (await SnapshotEventAsync(eventId)).ShouldBe(before);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task Update_without_a_usable_if_match_is_428(string? ifMatch)
    {
        (Guid eventId, _) = await ArrangeDraftAsync();
        string? before = await SnapshotEventAsync(eventId);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, UpdateBody(), ifMatch);

        response.StatusCode.ShouldBe((HttpStatusCode)428);
        (await ErrorCodeAsync(response)).ShouldBe("concurrency.if_match_required");
        (await SnapshotEventAsync(eventId)).ShouldBe(before);
    }

    [Fact]
    public async Task Two_concurrent_updates_with_the_same_etag_one_wins_one_gets_412()
    {
        // Both pass the ETag check; Postgres then serializes the two UPDATE ... WHERE xmin = @v: the second finds xmin
        // changed and matches no row, which EF Core reports as a concurrency conflict.
        (Guid eventId, string etag) = await ArrangeDraftAsync();

        HttpStatusCode[] statuses = await Task.WhenAll(
            StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, UpdateBody("Edit one"), etag)),
            StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, UpdateBody("Edit two"), etag)));

        statuses.ShouldBe([HttpStatusCode.OK, HttpStatusCode.PreconditionFailed], ignoreOrder: true);
    }

    [Fact]
    public async Task Update_cannot_change_the_venue_owner_or_status()
    {
        (Guid eventId, string etag) = await ArrangeDraftAsync();
        (Guid otherVenue, _) = await CreatePublishedVenueAsync("Other Hall");
        string body = $$"""
            {
              "name": "Renamed", "startsAt": "{{Now.AddDays(31):O}}", "endsAt": "{{Now.AddDays(31).AddHours(2):O}}", "timeZone": "Asia/Kolkata",
              "venueId": "{{otherVenue}}", "organizerId": "{{OrganizerBId}}", "status": "Published"
            }
            """;

        using HttpResponseMessage response = await SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, body, etag);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode json = await JsonAsync(response);
        json["venueId"]!.GetValue<Guid>().ShouldNotBe(otherVenue);
        json["status"]!.GetValue<string>().ShouldBe("Draft");
        (await ScalarAsync<Guid>("SELECT organizer_id FROM catalog.events WHERE id = @id", eventId)).ShouldBe(OrganizerAId);
    }

    [Fact]
    public async Task Update_with_invalid_fields_is_400()
    {
        (Guid eventId, string etag) = await ArrangeDraftAsync();
        object body = new { name = "Renamed", startsAt = Now.AddDays(5), endsAt = Now.AddDays(4), timeZone = "Asia/Kolkata" };

        using HttpResponseMessage response = await SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, body, etag);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await JsonAsync(response))["errors"]!.AsObject().Select(error => error.Key).ShouldBe(["EndsAt"]);
    }

    [Fact]
    public async Task Update_of_an_unknown_event_is_404()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Put, $"{Events}/{Guid.CreateVersion7()}", OrganizerA, UpdateBody(), "\"1\"");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.event_not_found");
    }

    [Fact]
    public async Task Get_of_an_unknown_event_is_404()
    {
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Events}/{Guid.CreateVersion7()}", OrganizerA))).ShouldBe(HttpStatusCode.NotFound);
    }

    // ---- Publish ----

    [Fact]
    public async Task Publish_without_tiers_is_409()
    {
        (Guid eventId, string etag) = await ArrangeDraftAsync();

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"{Events}/{eventId}/publish", OrganizerA, ifMatch: etag);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.event_has_no_tiers");
    }

    [Fact]
    public async Task Publish_with_a_tier_makes_it_public_and_a_second_publish_is_409()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        (Guid eventId, string etag) = await CreateEventAsync(OrganizerA, venueId);
        etag = await AddTierAsync(OrganizerA, eventId, sections[0], etag);

        using HttpResponseMessage published = await SendAsync(HttpMethod.Post, $"{Events}/{eventId}/publish", OrganizerA, ifMatch: etag);
        published.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await JsonAsync(published))["status"]!.GetValue<string>().ShouldBe("Published");
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Events}/{eventId}", null))).ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage again = await SendAsync(HttpMethod.Post, $"{Events}/{eventId}/publish", OrganizerA, ifMatch: ETagOf(published));
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(again)).ShouldBe("catalog.event_already_published");
    }

    [Fact]
    public async Task Publish_after_the_start_is_409()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        object body = new { venueId, name = "Soon", startsAt = Now.AddHours(1), endsAt = Now.AddHours(3), timeZone = "Asia/Kolkata" };
        using HttpResponseMessage created = await SendAsync(HttpMethod.Post, Events, OrganizerA, body);
        Guid eventId = (await JsonAsync(created))["id"]!.GetValue<Guid>();
        string etag = await AddTierAsync(OrganizerA, eventId, sections[0], ETagOf(created));

        Time.Advance(TimeSpan.FromHours(2)); // OrganizerA's token is minted at the new "now"

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"{Events}/{eventId}/publish", OrganizerA, ifMatch: etag);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.event_in_past");
    }

    // ---- Delete ----

    [Fact]
    public async Task Delete_of_a_draft_removes_it_and_its_tiers()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        (Guid eventId, string etag) = await CreateEventAsync(OrganizerA, venueId);
        etag = await AddTierAsync(OrganizerA, eventId, sections[0], etag);

        (await StatusOf(SendAsync(HttpMethod.Delete, $"{Events}/{eventId}", OrganizerA, ifMatch: etag))).ShouldBe(HttpStatusCode.NoContent);

        (await SnapshotEventAsync(eventId)).ShouldBeNull();
        (await CountAsync("pricing_tiers")).ShouldBe(0);
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Events}/{eventId}", OrganizerA))).ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_of_a_published_event_is_409()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        Guid eventId = await CreatePublishedEventAsync(OrganizerA, venueId, sections[0]);
        using HttpResponseMessage get = await SendAsync(HttpMethod.Get, $"{Events}/{eventId}", OrganizerA);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, $"{Events}/{eventId}", OrganizerA, ifMatch: ETagOf(get));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.event_published");
        (await SnapshotEventAsync(eventId)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Delete_with_a_stale_etag_is_412_and_keeps_the_event()
    {
        (Guid eventId, string staleETag) = await ArrangeDraftAsync();
        (await StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, UpdateBody(), staleETag))).ShouldBe(HttpStatusCode.OK);

        (await StatusOf(SendAsync(HttpMethod.Delete, $"{Events}/{eventId}", OrganizerA, ifMatch: staleETag))).ShouldBe(HttpStatusCode.PreconditionFailed);

        (await SnapshotEventAsync(eventId)).ShouldNotBeNull();
    }

    private async Task<(Guid EventId, string ETag)> ArrangeDraftAsync()
    {
        (Guid venueId, _) = await CreatePublishedVenueAsync();
        return await CreateEventAsync(OrganizerA, venueId);
    }

    private async Task<T> ScalarAsync<T>(string sql, Guid id)
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(Postgres.AdminConnectionString, CancellationToken);
        await using NpgsqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("id", id);
        return (T)(await command.ExecuteScalarAsync(CancellationToken))!;
    }
}
