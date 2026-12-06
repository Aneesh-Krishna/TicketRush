using System.Net;
using System.Text.Json.Nodes;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Catalog;

/// <summary>Pricing tiers: one per section per event, in the market's currency, only while the event is a draft.</summary>
public sealed class PricingTierTests(PostgresFixture postgres) : CatalogTest(postgres)
{
    [Fact]
    public async Task Add_returns_201_with_the_updated_event_and_a_new_event_etag()
    {
        (Guid eventId, string etag, Guid[] sections) = await ArrangeAsync();

        using HttpResponseMessage response = await AddAsync(eventId, sections[0], etag, price: 1499.50m);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        ETagOf(response).ShouldNotBe(etag);
        JsonNode tier = (await JsonAsync(response))["tiers"]![0]!;
        tier["sectionId"]!.GetValue<Guid>().ShouldBe(sections[0]);
        tier["price"]!.GetValue<decimal>().ShouldBe(1499.50m);
        tier["currency"]!.GetValue<string>().ShouldBe("INR");
        response.Headers.Location!.OriginalString.ShouldBe($"{Events}/{eventId}/tiers/{tier["id"]!.GetValue<Guid>()}");
    }

    [Fact]
    public async Task A_tier_change_makes_the_old_event_etag_stale()
    {
        // The event and its tiers share one version: editing the event with an ETag from before the tier change is 412.
        (Guid eventId, string etag, Guid[] sections) = await ArrangeAsync();
        (await StatusOf(AddAsync(eventId, sections[0], etag))).ShouldBe(HttpStatusCode.Created);

        (await StatusOf(SendAsync(HttpMethod.Put, $"{Events}/{eventId}", OrganizerA, UpdateBody(), etag))).ShouldBe(HttpStatusCode.PreconditionFailed);
    }

    [Fact]
    public async Task Add_in_another_currency_is_400()
    {
        (Guid eventId, string etag, Guid[] sections) = await ArrangeAsync();

        using HttpResponseMessage response = await AddAsync(eventId, sections[0], etag, currency: "USD");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.currency_mismatch");
        (await CountAsync("pricing_tiers")).ShouldBe(0);
    }

    [Fact]
    public async Task Add_for_another_venues_section_is_400()
    {
        (Guid eventId, string etag, _) = await ArrangeAsync();
        (_, Guid[] otherSections) = await CreatePublishedVenueAsync("Other Hall");

        using HttpResponseMessage response = await AddAsync(eventId, otherSections[0], etag);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.section_not_in_venue");
    }

    [Fact]
    public async Task Add_a_second_tier_for_the_same_section_is_409()
    {
        (Guid eventId, string etag, Guid[] sections) = await ArrangeAsync();
        etag = await AddTierAsync(OrganizerA, eventId, sections[0], etag);

        using HttpResponseMessage response = await AddAsync(eventId, sections[0], etag);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.tier_exists");
        (await CountAsync("pricing_tiers")).ShouldBe(1);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("10.001")]
    [InlineData("1000000.01")]
    public async Task Add_with_an_invalid_price_is_400(string price)
    {
        (Guid eventId, string etag, Guid[] sections) = await ArrangeAsync();

        using HttpResponseMessage response = await AddAsync(eventId, sections[0], etag, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await JsonAsync(response))["errors"]!.AsObject().Select(error => error.Key).ShouldBe(["Price"]);
    }

    [Fact]
    public async Task Add_without_if_match_is_428()
    {
        (Guid eventId, _, Guid[] sections) = await ArrangeAsync();

        (await StatusOf(AddAsync(eventId, sections[0], etag: null))).ShouldBe((HttpStatusCode)428);
    }

    [Fact]
    public async Task Update_changes_name_and_price()
    {
        (Guid eventId, string etag, Guid[] sections) = await ArrangeAsync();
        using HttpResponseMessage added = await AddAsync(eventId, sections[0], etag);
        Guid tierId = (await JsonAsync(added))["tiers"]![0]!["id"]!.GetValue<Guid>();

        using HttpResponseMessage response = await SendAsync(
            HttpMethod.Put, $"{Events}/{eventId}/tiers/{tierId}", OrganizerA, new { name = "Premium", price = 2500m, currency = "INR" }, ETagOf(added));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode tier = (await JsonAsync(response))["tiers"]![0]!;
        tier["name"]!.GetValue<string>().ShouldBe("Premium");
        tier["price"]!.GetValue<decimal>().ShouldBe(2500m);
    }

    [Fact]
    public async Task Update_with_a_stale_etag_is_412()
    {
        (Guid eventId, string etag, Guid[] sections) = await ArrangeAsync();
        using HttpResponseMessage added = await AddAsync(eventId, sections[0], etag);
        Guid tierId = (await JsonAsync(added))["tiers"]![0]!["id"]!.GetValue<Guid>();

        using HttpResponseMessage response = await SendAsync(
            HttpMethod.Put, $"{Events}/{eventId}/tiers/{tierId}", OrganizerA, new { name = "Premium", price = 2500m, currency = "INR" }, etag);

        response.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
    }

    [Fact]
    public async Task Update_or_delete_of_an_unknown_tier_is_404()
    {
        (Guid eventId, string etag, _) = await ArrangeAsync();
        Guid unknown = Guid.CreateVersion7();

        using HttpResponseMessage update = await SendAsync(
            HttpMethod.Put, $"{Events}/{eventId}/tiers/{unknown}", OrganizerA, new { name = "X", price = 1m, currency = "INR" }, etag);
        using HttpResponseMessage delete = await SendAsync(HttpMethod.Delete, $"{Events}/{eventId}/tiers/{unknown}", OrganizerA, ifMatch: etag);

        update.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(update)).ShouldBe("catalog.tier_not_found");
        delete.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_removes_the_tier()
    {
        (Guid eventId, string etag, Guid[] sections) = await ArrangeAsync();
        using HttpResponseMessage added = await AddAsync(eventId, sections[0], etag);
        Guid tierId = (await JsonAsync(added))["tiers"]![0]!["id"]!.GetValue<Guid>();

        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, $"{Events}/{eventId}/tiers/{tierId}", OrganizerA, ifMatch: ETagOf(added));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await JsonAsync(response))["tiers"]!.AsArray().ShouldBeEmpty();
        (await CountAsync("pricing_tiers")).ShouldBe(0);
    }

    [Fact]
    public async Task Tier_writes_on_a_published_event_are_409()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        Guid eventId = await CreatePublishedEventAsync(OrganizerA, venueId, sections[0]);
        using HttpResponseMessage get = await SendAsync(HttpMethod.Get, $"{Events}/{eventId}", OrganizerA);

        using HttpResponseMessage response = await AddAsync(eventId, sections[1], ETagOf(get));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(response)).ShouldBe("catalog.event_published");
    }

    private async Task<(Guid EventId, string ETag, Guid[] Sections)> ArrangeAsync()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        (Guid eventId, string etag) = await CreateEventAsync(OrganizerA, venueId);
        return (eventId, etag, sections);
    }

    private Task<HttpResponseMessage> AddAsync(Guid eventId, Guid sectionId, string? etag, decimal price = 1500m, string currency = "INR") =>
        SendAsync(HttpMethod.Post, $"{Events}/{eventId}/tiers", OrganizerA, new { sectionId, name = "Standard", price, currency }, etag);
}
