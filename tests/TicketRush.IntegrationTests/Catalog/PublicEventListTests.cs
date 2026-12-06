using System.Net;
using System.Text.Json.Nodes;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Catalog;

/// <summary>GET /events: anonymous, published and upcoming only, paged with at most 100 a page.</summary>
public sealed class PublicEventListTests(PostgresFixture postgres) : CatalogTest(postgres)
{
    [Fact]
    public async Task Anonymous_list_shows_only_published_events_soonest_first()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        await CreatePublishedEventAtAsync(venueId, sections[0], "Later", daysAhead: 20);
        await CreatePublishedEventAtAsync(venueId, sections[0], "Sooner", daysAhead: 10);
        await CreateEventAsync(OrganizerB, venueId, "Secret draft");

        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, Events, null);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode page = await JsonAsync(response);
        page["items"]!.AsArray().Select(evt => evt!["name"]!.GetValue<string>()).ShouldBe(["Sooner", "Later"]);
        page["totalCount"]!.GetValue<int>().ShouldBe(2);
        page["items"]![0]!["venueName"]!.GetValue<string>().ShouldBe("Grand Hall");
    }

    [Fact]
    public async Task Default_page_is_1_of_20()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, Events, null);

        JsonNode page = await JsonAsync(response);
        page["page"]!.GetValue<int>().ShouldBe(1);
        page["pageSize"]!.GetValue<int>().ShouldBe(20);
        page["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Pages_split_the_list_without_overlap()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        for (int day = 1; day <= 3; day++)
        {
            await CreatePublishedEventAtAsync(venueId, sections[0], $"Day {day}", daysAhead: day * 5);
        }

        JsonNode first = await JsonAsync(await SendAsync(HttpMethod.Get, $"{Events}?page=1&pageSize=2", null));
        JsonNode second = await JsonAsync(await SendAsync(HttpMethod.Get, $"{Events}?page=2&pageSize=2", null));

        first["items"]!.AsArray().Select(evt => evt!["name"]!.GetValue<string>()).ShouldBe(["Day 1", "Day 2"]);
        second["items"]!.AsArray().Select(evt => evt!["name"]!.GetValue<string>()).ShouldBe(["Day 3"]);
        first["totalCount"]!.GetValue<int>().ShouldBe(3);
    }

    [Fact]
    public async Task Page_size_of_100_is_allowed()
    {
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Events}?pageSize=100", null))).ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("pageSize=101")]
    [InlineData("pageSize=100000")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=-1")]
    [InlineData("page=0")]
    [InlineData("page=501")]
    public async Task Out_of_range_paging_is_400(string query)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"{Events}?{query}", null);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Non_numeric_page_size_is_400()
    {
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Events}?pageSize=lots", null))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Ended_events_drop_off_the_list()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        await CreatePublishedEventAtAsync(venueId, sections[0], "Soon over", daysAhead: 1);

        Time.Advance(TimeSpan.FromDays(2));

        JsonNode page = await JsonAsync(await SendAsync(HttpMethod.Get, Events, null));
        page["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Another_markets_list_does_not_show_these_events()
    {
        (Guid venueId, Guid[] sections) = await CreatePublishedVenueAsync();
        await CreatePublishedEventAtAsync(venueId, sections[0], "Mumbai gig", daysAhead: 10);

        JsonNode uk = await JsonAsync(await SendAsync(HttpMethod.Get, Events, null, market: "UK"));

        uk["items"]!.AsArray().ShouldBeEmpty();
        uk["totalCount"]!.GetValue<int>().ShouldBe(0);
    }

    private async Task CreatePublishedEventAtAsync(Guid venueId, Guid sectionId, string name, int daysAhead)
    {
        object body = new { venueId, name, startsAt = Now.AddDays(daysAhead), endsAt = Now.AddDays(daysAhead).AddHours(3), timeZone = "Asia/Kolkata" };
        using HttpResponseMessage created = await SendAsync(HttpMethod.Post, Events, OrganizerA, body);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        Guid id = (await JsonAsync(created))["id"]!.GetValue<Guid>();
        string etag = await AddTierAsync(OrganizerA, id, sectionId, ETagOf(created));
        (await StatusOf(SendAsync(HttpMethod.Post, $"{Events}/{id}/publish", OrganizerA, ifMatch: etag))).ShouldBe(HttpStatusCode.OK);
    }
}

/// <summary>The "public" rate limit on anonymous catalog reads, with a small limit so the test can reach it.</summary>
public sealed class PublicRateLimitTests(PostgresFixture postgres)
    : CatalogTest(postgres, new Dictionary<string, string?> { ["RateLimiting:PublicPermitLimit"] = "3" })
{
    [Fact]
    public async Task Public_list_returns_429_once_the_limit_is_used_up()
    {
        for (int i = 0; i < 3; i++)
        {
            (await StatusOf(SendAsync(HttpMethod.Get, Events, null))).ShouldBe(HttpStatusCode.OK);
        }

        using HttpResponseMessage rejected = await SendAsync(HttpMethod.Get, Events, null);

        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Headers.Contains("Retry-After").ShouldBeTrue();
    }

    [Fact]
    public async Task Public_limit_is_shared_by_every_public_catalog_endpoint()
    {
        // One per-IP bucket for all of them: a scraper can't get 3x the budget by spreading over three endpoints.
        (await StatusOf(SendAsync(HttpMethod.Get, Events, null))).ShouldBe(HttpStatusCode.OK);
        (await StatusOf(SendAsync(HttpMethod.Get, Venues, null))).ShouldBe(HttpStatusCode.OK);
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Events}/{Guid.CreateVersion7()}", null))).ShouldBe(HttpStatusCode.NotFound);

        (await StatusOf(SendAsync(HttpMethod.Get, Venues, null))).ShouldBe(HttpStatusCode.TooManyRequests);
    }
}
