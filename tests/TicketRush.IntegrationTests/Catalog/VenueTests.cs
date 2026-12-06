using System.Net;
using System.Text.Json.Nodes;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Catalog;

/// <summary>Venues and seat maps: admins create and publish them; anyone reads published ones.</summary>
public sealed class VenueTests(PostgresFixture postgres) : CatalogTest(postgres)
{
    [Fact]
    public async Task Admin_creates_a_draft_venue_with_one_row_per_seat()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Venues, Admin, VenueBody());

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        JsonNode body = await JsonAsync(response);
        body["status"]!.GetValue<string>().ShouldBe("Draft");
        body["totalSeats"]!.GetValue<int>().ShouldBe(30);
        response.Headers.Location!.OriginalString.ShouldBe($"{Venues}/{body["id"]!.GetValue<Guid>()}");
        (await CountAsync("seats")).ShouldBe(30);
        (await CountAsync("seat_rows")).ShouldBe(3);
        (await CountAsync("sections")).ShouldBe(2);
    }

    [Theory]
    [InlineData("organizer", HttpStatusCode.Forbidden)]
    [InlineData("customer", HttpStatusCode.Forbidden)]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    public async Task Only_admins_create_venues(string? caller, HttpStatusCode expected)
    {
        string? token = caller switch { "organizer" => OrganizerA, "customer" => Customer, _ => null };

        (await StatusOf(SendAsync(HttpMethod.Post, Venues, token, VenueBody()))).ShouldBe(expected);

        (await CountAsync("venues")).ShouldBe(0);
    }

    [Fact]
    public async Task Create_with_invalid_seat_map_is_400_and_writes_nothing()
    {
        object body = new { name = "Hall", city = "Mumbai", addressLine = "1 Road", sections = new object[] { new { name = "Stalls", rows = Array.Empty<object>() } } };

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, Venues, Admin, body);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await JsonAsync(response))["errors"]!.AsObject().Select(error => error.Key).ShouldContain("Sections[0].Rows");
        (await CountAsync("venues")).ShouldBe(0);
    }

    [Fact]
    public async Task Create_with_null_sections_is_400_not_500()
    {
        object body = new { name = "Hall", city = "Mumbai", addressLine = "1 Road", sections = (object?)null };

        (await StatusOf(SendAsync(HttpMethod.Post, Venues, Admin, body))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Draft_venue_is_404_to_everyone_but_admins()
    {
        Guid venueId = await CreateVenueAsync();

        (await StatusOf(SendAsync(HttpMethod.Get, $"{Venues}/{venueId}", null))).ShouldBe(HttpStatusCode.NotFound);
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Venues}/{venueId}", OrganizerA))).ShouldBe(HttpStatusCode.NotFound);
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Venues}/{venueId}/seat-map", null))).ShouldBe(HttpStatusCode.NotFound);
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Venues}/{venueId}", Admin))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Published_venue_and_seat_map_are_public()
    {
        (Guid venueId, _) = await CreatePublishedVenueAsync();

        using HttpResponseMessage venue = await SendAsync(HttpMethod.Get, $"{Venues}/{venueId}", null);
        using HttpResponseMessage seatMap = await SendAsync(HttpMethod.Get, $"{Venues}/{venueId}/seat-map", null);

        venue.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await JsonAsync(venue))["status"]!.GetValue<string>().ShouldBe("Published");
        seatMap.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode map = await JsonAsync(seatMap);
        map["totalSeats"]!.GetValue<int>().ShouldBe(30);
        JsonArray sections = map["sections"]!.AsArray();
        sections.Select(section => section!["name"]!.GetValue<string>()).ShouldBe(["Stalls", "Balcony"]); // the order sent
        JsonArray rowA = sections[0]!["rows"]![0]!["seats"]!.AsArray();
        rowA.Select(seat => seat!["number"]!.GetValue<int>()).ShouldBe(Enumerable.Range(1, 10));
        rowA.Select(seat => seat!["id"]!.GetValue<Guid>()).Distinct().Count().ShouldBe(10);
    }

    [Fact]
    public async Task Publish_twice_is_409_and_only_admins_publish()
    {
        Guid venueId = await CreateVenueAsync();

        (await StatusOf(SendAsync(HttpMethod.Post, $"{Venues}/{venueId}/publish", OrganizerA))).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusOf(SendAsync(HttpMethod.Post, $"{Venues}/{venueId}/publish", Admin))).ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage again = await SendAsync(HttpMethod.Post, $"{Venues}/{venueId}/publish", Admin);
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(again)).ShouldBe("catalog.venue_already_published");
    }

    [Fact]
    public async Task Publish_or_get_of_an_unknown_venue_is_404()
    {
        Guid unknown = Guid.CreateVersion7();

        (await StatusOf(SendAsync(HttpMethod.Post, $"{Venues}/{unknown}/publish", Admin))).ShouldBe(HttpStatusCode.NotFound);
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Venues}/{unknown}", null))).ShouldBe(HttpStatusCode.NotFound);
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Venues}/{unknown}/seat-map", null))).ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Venue_of_another_market_is_404()
    {
        (Guid venueId, _) = await CreatePublishedVenueAsync(); // IN

        (await StatusOf(SendAsync(HttpMethod.Get, $"{Venues}/{venueId}", null, market: "UK"))).ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task List_shows_published_venues_only_by_name()
    {
        await CreatePublishedVenueAsync("Zenith Arena");
        await CreatePublishedVenueAsync("Apollo Theatre");
        await CreateVenueAsync("Draft Dome");

        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, Venues, null);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode page = await JsonAsync(response);
        page["items"]!.AsArray().Select(venue => venue!["name"]!.GetValue<string>()).ShouldBe(["Apollo Theatre", "Zenith Arena"]);
        page["totalCount"]!.GetValue<int>().ShouldBe(2);
    }

    [Fact]
    public async Task List_page_size_over_100_is_400()
    {
        (await StatusOf(SendAsync(HttpMethod.Get, $"{Venues}?pageSize=101", null))).ShouldBe(HttpStatusCode.BadRequest);
    }
}
