using System.Net;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Catalog;

/// <summary>
/// BOLA (OWASP API1): organizer B, a legitimate organizer, aims every event endpoint at organizer A's event. Each
/// attempt must be a 404 (not 403: a 403 would confirm the event exists), and the row must be byte-for-byte unchanged
/// afterwards. B even sends A's *current* ETag, so the only thing stopping the write is the ownership check.
/// </summary>
public sealed class EventOwnershipTests(PostgresFixture postgres) : CatalogTest(postgres)
{
    [Fact]
    public async Task OrganizerB_get_of_organizerA_draft_is_404()
    {
        (Guid eventId, _) = await ArrangeDraftOfAAsync();

        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"{Events}/{eventId}", OrganizerB);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.event_not_found");
    }

    [Fact]
    public async Task OrganizerB_put_on_organizerA_event_is_404_and_changes_nothing()
    {
        (Guid eventId, string etag) = await ArrangeDraftOfAAsync();
        string? before = await SnapshotEventAsync(eventId);

        (await StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerB, UpdateBody("Hijacked"), etag)))
            .ShouldBe(HttpStatusCode.NotFound);

        (await SnapshotEventAsync(eventId)).ShouldBe(before);
    }

    [Fact]
    public async Task OrganizerB_delete_of_organizerA_event_is_404_and_changes_nothing()
    {
        (Guid eventId, string etag) = await ArrangeDraftOfAAsync();
        string? before = await SnapshotEventAsync(eventId);

        (await StatusOf(SendAsync(HttpMethod.Delete, $"{Events}/{eventId}", OrganizerB, ifMatch: etag))).ShouldBe(HttpStatusCode.NotFound);

        string? after = await SnapshotEventAsync(eventId);
        after.ShouldNotBeNull("the event must still exist");
        after.ShouldBe(before);
    }

    [Fact]
    public async Task OrganizerB_put_on_organizerA_published_event_is_404_and_changes_nothing()
    {
        // Published events are readable by B, but still not writable: reading is public, writing is the owner's.
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        Guid eventId = await CreatePublishedEventAsync(OrganizerA, venueId, sections[0]);
        using HttpResponseMessage get = await SendAsync(HttpMethod.Get, $"{Events}/{eventId}", OrganizerB);
        get.StatusCode.ShouldBe(HttpStatusCode.OK);
        string? before = await SnapshotEventAsync(eventId);

        (await StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerB, UpdateBody("Hijacked"), ETagOf(get))))
            .ShouldBe(HttpStatusCode.NotFound);

        (await SnapshotEventAsync(eventId)).ShouldBe(before);
    }

    [Fact]
    public async Task OrganizerB_publish_of_organizerA_event_is_404_and_changes_nothing()
    {
        (Guid eventId, string etag) = await ArrangeDraftOfAAsync();
        string? before = await SnapshotEventAsync(eventId);

        (await StatusOf(SendAsync(HttpMethod.Post, $"{Events}/{eventId}/publish", OrganizerB, ifMatch: etag))).ShouldBe(HttpStatusCode.NotFound);

        (await SnapshotEventAsync(eventId)).ShouldBe(before);
    }

    [Fact]
    public async Task OrganizerB_tier_writes_on_organizerA_event_are_404_and_change_nothing()
    {
        (Guid eventId, string etag, Guid tierId, Guid otherSection) = await ArrangeDraftOfAWithTierAsync();
        string? before = await SnapshotEventAsync(eventId);

        (await StatusOf(SendAsync(HttpMethod.Post, $"{Events}/{eventId}/tiers", OrganizerB,
            new { sectionId = otherSection, name = "Cheap", price = 1m, currency = "INR" }, etag))).ShouldBe(HttpStatusCode.NotFound);
        (await StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}/tiers/{tierId}", OrganizerB,
            new { name = "Cheap", price = 1m, currency = "INR" }, etag))).ShouldBe(HttpStatusCode.NotFound);
        (await StatusOf(SendAsync(HttpMethod.Delete, $"{Events}/{eventId}/tiers/{tierId}", OrganizerB, ifMatch: etag)))
            .ShouldBe(HttpStatusCode.NotFound);

        (await SnapshotEventAsync(eventId)).ShouldBe(before);
    }

    [Fact]
    public async Task Not_your_event_and_no_such_event_get_identical_404s()
    {
        (Guid eventId, string etag) = await ArrangeDraftOfAAsync();

        using HttpResponseMessage notYours = await SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerB, UpdateBody(), etag);
        using HttpResponseMessage missing = await SendAsync(HttpMethod.Put, $"{Events}/{Guid.CreateVersion7()}", OrganizerB, UpdateBody(), etag);

        notYours.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ComparableBodyAsync(notYours)).ShouldBe(await ComparableBodyAsync(missing));
    }

    [Fact]
    public async Task OrganizerB_without_if_match_still_gets_404_not_428()
    {
        // The ETag check runs after the ownership check: a 428 here would confirm the event exists.
        (Guid eventId, _) = await ArrangeDraftOfAAsync();

        (await StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerB, UpdateBody()))).ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Anonymous_put_is_401_and_changes_nothing()
    {
        (Guid eventId, string etag) = await ArrangeDraftOfAAsync();
        string? before = await SnapshotEventAsync(eventId);

        (await StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", null, UpdateBody("Hijacked"), etag))).ShouldBe(HttpStatusCode.Unauthorized);

        (await SnapshotEventAsync(eventId)).ShouldBe(before);
    }

    [Fact]
    public async Task Customer_put_is_403_and_changes_nothing()
    {
        // 403 is fine here: it says "customers can't edit events", which is true of every event, existing or not.
        (Guid eventId, string etag) = await ArrangeDraftOfAAsync();
        string? before = await SnapshotEventAsync(eventId);

        (await StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", Customer, UpdateBody("Hijacked"), etag))).ShouldBe(HttpStatusCode.Forbidden);

        (await SnapshotEventAsync(eventId)).ShouldBe(before);
    }

    [Fact]
    public async Task Anonymous_delete_is_401_and_customer_delete_is_403()
    {
        (Guid eventId, string etag) = await ArrangeDraftOfAAsync();

        (await StatusOf(SendAsync(HttpMethod.Delete, $"{Events}/{eventId}", null, ifMatch: etag))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusOf(SendAsync(HttpMethod.Delete, $"{Events}/{eventId}", Customer, ifMatch: etag))).ShouldBe(HttpStatusCode.Forbidden);
        (await SnapshotEventAsync(eventId)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Admin_who_is_not_the_owner_gets_404_on_put()
    {
        // Admins pass the Organizer policy, but ownership is about the organizer_id, not the role.
        (Guid eventId, string etag) = await ArrangeDraftOfAAsync();
        string? before = await SnapshotEventAsync(eventId);

        (await StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", Admin, UpdateBody("Hijacked"), etag))).ShouldBe(HttpStatusCode.NotFound);

        (await SnapshotEventAsync(eventId)).ShouldBe(before);
    }

    [Theory]
    [InlineData(false)] // anonymous
    [InlineData(true)]  // a customer
    public async Task Draft_is_404_for_anyone_but_its_owner(bool signedIn)
    {
        (Guid eventId, _) = await ArrangeDraftOfAAsync();

        (await StatusOf(SendAsync(HttpMethod.Get, $"{Events}/{eventId}", signedIn ? Customer : null))).ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Owner_sees_their_draft_with_its_etag()
    {
        (Guid eventId, string etag) = await ArrangeDraftOfAAsync();

        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"{Events}/{eventId}", OrganizerA);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        ETagOf(response).ShouldBe(etag);
        (await JsonAsync(response))["status"]!.GetValue<string>().ShouldBe("Draft");
    }

    [Fact]
    public async Task Published_event_is_readable_by_anyone()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        Guid eventId = await CreatePublishedEventAsync(OrganizerA, venueId, sections[0]);

        (await StatusOf(SendAsync(HttpMethod.Get, $"{Events}/{eventId}", null))).ShouldBe(HttpStatusCode.OK);
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Events}/{eventId}", OrganizerB))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Response_does_not_reveal_the_organizer_id()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        Guid eventId = await CreatePublishedEventAsync(OrganizerA, venueId, sections[0]);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"{Events}/{eventId}", null);

        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldNotContain(OrganizerAId.ToString());
    }

    [Fact]
    public async Task Owner_in_another_market_gets_404()
    {
        // Markets are not an authorization boundary, but they do scope data: the IN event doesn't exist in UK.
        (Guid eventId, string etag) = await ArrangeDraftOfAAsync();

        (await StatusOf(SendAsync(HttpMethod.Get, $"{Events}/{eventId}", OrganizerA, market: "UK"))).ShouldBe(HttpStatusCode.NotFound);
        (await StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, UpdateBody(), etag, market: "UK")))
            .ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task<(Guid EventId, string ETag)> ArrangeDraftOfAAsync()
    {
        (Guid venueId, _) = await CreatePublishedVenueAsync();
        return await CreateEventAsync(OrganizerA, venueId);
    }

    private async Task<(Guid EventId, string ETag, Guid TierId, Guid OtherSection)> ArrangeDraftOfAWithTierAsync()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        (Guid eventId, string etag) = await CreateEventAsync(OrganizerA, venueId);
        using HttpResponseMessage added = await SendAsync(
            HttpMethod.Post, $"{Events}/{eventId}/tiers", OrganizerA, new { sectionId = sections[0], name = "Stalls", price = 1500m, currency = "INR" }, etag);
        added.StatusCode.ShouldBe(HttpStatusCode.Created);
        Guid tierId = (await JsonAsync(added))["tiers"]![0]!["id"]!.GetValue<Guid>();
        return (eventId, ETagOf(added), tierId, sections[1]);
    }
}
