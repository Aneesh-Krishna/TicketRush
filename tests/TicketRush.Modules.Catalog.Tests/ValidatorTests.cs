using FluentValidation.Results;

using Microsoft.Extensions.Time.Testing;

using TicketRush.Modules.Catalog.Common;
using TicketRush.Modules.Catalog.Features.Events.CreateEvent;
using TicketRush.Modules.Catalog.Features.Events.UpdateEvent;
using TicketRush.Modules.Catalog.Features.Tiers;
using TicketRush.Modules.Catalog.Features.Venues.CreateVenue;

namespace TicketRush.Modules.Catalog.Tests;

public sealed class CreateVenueRequestValidatorTests
{
    private readonly CreateVenueRequestValidator _validator = new();

    [Fact]
    public void Valid_venue_passes()
    {
        _validator.Validate(Venue()).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Missing_sections_fail()
    {
        Errors(Venue() with { Sections = null }).ShouldContain("Sections");
        Errors(Venue() with { Sections = [] }).ShouldContain("Sections");
    }

    [Fact]
    public void Duplicate_section_names_ignoring_case_fail()
    {
        Errors(Venue(new SectionInput("Stalls", [new RowInput("A", 10)]), new SectionInput("STALLS", [new RowInput("A", 10)])))
            .ShouldContain("Sections");
    }

    [Fact]
    public void Duplicate_row_labels_in_a_section_fail()
    {
        Errors(Venue(new SectionInput("Stalls", [new RowInput("A", 10), new RowInput("a", 10)]))).ShouldContain("Sections[0].Rows");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(CatalogRules.MaxSeatsPerRow + 1)]
    public void Seat_count_out_of_range_fails(int seats)
    {
        Errors(Venue(new SectionInput("Stalls", [new RowInput("A", seats)]))).ShouldContain("Sections[0].Rows[0].Seats");
    }

    [Fact]
    public void More_seats_than_the_venue_limit_fail()
    {
        // 100 sections x 100 rows x 11 seats = 110,000 > 100,000, though each row and section is within its own limit.
        SectionInput[] sections = [.. Enumerable.Range(0, CatalogRules.MaxSectionsPerSeatMap).Select(s => new SectionInput(
            $"S{s}", [.. Enumerable.Range(0, CatalogRules.MaxRowsPerSection).Select(r => new RowInput($"R{r}", 11))]))];

        Errors(Venue(sections)).ShouldContain("Sections");
    }

    [Fact]
    public void Too_many_sections_fail()
    {
        SectionInput[] sections = [.. Enumerable.Range(0, CatalogRules.MaxSectionsPerSeatMap + 1)
            .Select(s => new SectionInput($"S{s}", [new RowInput("A", 1)]))];

        Errors(Venue(sections)).ShouldContain("Sections");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" Grand Hall")]
    [InlineData("Grand\nHall")]
    public void Bad_names_fail(string name)
    {
        Errors(Venue() with { Name = name }).ShouldContain("Name");
    }

    [Fact]
    public void Name_at_the_length_limit_passes_and_one_more_fails()
    {
        _validator.Validate(Venue() with { Name = new string('x', CatalogRules.MaxVenueNameLength) }).IsValid.ShouldBeTrue();
        Errors(Venue() with { Name = new string('x', CatalogRules.MaxVenueNameLength + 1) }).ShouldContain("Name");
    }

    [Fact]
    public void Missing_rows_fail()
    {
        Errors(Venue(new SectionInput("Stalls", null))).ShouldContain("Sections[0].Rows");
        Errors(Venue(new SectionInput("Stalls", []))).ShouldContain("Sections[0].Rows");
    }

    [Fact]
    public void Null_section_entry_fails()
    {
        Errors(Venue() with { Sections = [null!] }).ShouldContain("Sections[0]");
    }

    private static CreateVenueRequest Venue(params SectionInput[] sections) => new(
        "Grand Hall",
        "Mumbai",
        "1 Marine Drive",
        sections.Length > 0 ? sections : [new SectionInput("Stalls", [new RowInput("A", 10), new RowInput("B", 12)])]);

    private string[] Errors(CreateVenueRequest request) =>
        [.. _validator.Validate(request).Errors.Select(error => error.PropertyName).Distinct()];
}

public sealed class EventRequestValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Now);

    [Fact]
    public void Valid_create_passes_with_or_without_a_time_zone()
    {
        Validate(Create()).IsValid.ShouldBeTrue();
        Validate(Create() with { TimeZone = null }).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Start_in_the_past_fails()
    {
        Errors(Create() with { StartsAt = Now.AddMinutes(-1) }).ShouldContain("StartsAt");
    }

    [Fact]
    public void Start_too_far_ahead_fails()
    {
        DateTimeOffset start = Now + CatalogRules.MaxScheduleAhead + TimeSpan.FromDays(1);
        Errors(Create() with { StartsAt = start, EndsAt = start.AddHours(2) }).ShouldContain("StartsAt");
    }

    [Fact]
    public void End_not_after_start_fails()
    {
        CreateEventRequest request = Create();
        Errors(request with { EndsAt = request.StartsAt }).ShouldContain("EndsAt");
    }

    [Fact]
    public void Event_longer_than_the_limit_fails()
    {
        CreateEventRequest request = Create();
        Errors(request with { EndsAt = request.StartsAt + CatalogRules.MaxEventDuration + TimeSpan.FromHours(1) }).ShouldContain("EndsAt");
    }

    [Theory]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("not a zone")]
    public void Unknown_time_zone_fails(string zone)
    {
        Errors(Create() with { TimeZone = zone }).ShouldContain("TimeZone");
    }

    [Fact]
    public void Empty_venue_id_fails()
    {
        Errors(Create() with { VenueId = Guid.Empty }).ShouldContain("VenueId");
    }

    [Fact]
    public void Description_may_have_line_breaks_but_not_other_control_characters()
    {
        Validate(Create() with { Description = "Line one\r\nLine two\tend" }).IsValid.ShouldBeTrue();
        Errors(Create() with { Description = "bell\u0007" }).ShouldContain("Description");
    }

    [Fact]
    public void Update_requires_a_time_zone()
    {
        UpdateEventRequestValidator validator = new(_time);
        UpdateEventRequest request = new("Concert", null, Now.AddDays(10), Now.AddDays(10).AddHours(3), null!);

        validator.Validate(request).Errors.Select(error => error.PropertyName).ShouldContain("TimeZone");
    }

    [Fact]
    public void Iana_check_accepts_iana_ids()
    {
        ScheduleRules.IsIanaTimeZone("Europe/London").ShouldBeTrue();
        ScheduleRules.IsIanaTimeZone("Asia/Kolkata").ShouldBeTrue();
        ScheduleRules.IsIanaTimeZone(null).ShouldBeFalse();
        ScheduleRules.IsIanaTimeZone("").ShouldBeFalse();
    }

    private static CreateEventRequest Create() =>
        new(Guid.CreateVersion7(), "Concert", "An evening of music.", Now.AddDays(10), Now.AddDays(10).AddHours(3), "Asia/Kolkata");

    private ValidationResult Validate(CreateEventRequest request) => new CreateEventRequestValidator(_time).Validate(request);

    private string[] Errors(CreateEventRequest request) => [.. Validate(request).Errors.Select(error => error.PropertyName).Distinct()];
}

public sealed class PricingTierRequestValidatorTests
{
    private readonly AddPricingTierRequestValidator _validator = new();

    [Theory]
    [InlineData("0")]
    [InlineData("499.99")]
    [InlineData("1000000")]
    [InlineData("10.50")]
    public void Valid_prices_pass(string price)
    {
        _validator.Validate(Tier(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture))).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("-0.01")]
    [InlineData("1000000.01")]
    [InlineData("10.001")]
    public void Invalid_prices_fail(string price)
    {
        Errors(Tier(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture))).ShouldContain("Price");
    }

    [Theory]
    [InlineData("inr")]
    [InlineData("IN")]
    [InlineData("INRR")]
    [InlineData("")]
    public void Malformed_currency_fails(string currency)
    {
        Errors(Tier(100m) with { Currency = currency }).ShouldContain("Currency");
    }

    [Fact]
    public void Empty_section_fails()
    {
        Errors(Tier(100m) with { SectionId = Guid.Empty }).ShouldContain("SectionId");
    }

    private static AddPricingTierRequest Tier(decimal price) => new(Guid.CreateVersion7(), "Stalls", price, "INR");

    private string[] Errors(AddPricingTierRequest request) =>
        [.. _validator.Validate(request).Errors.Select(error => error.PropertyName).Distinct()];
}

public sealed class PageQueryValidatorTests
{
    private readonly PageQueryValidator _validator = new();

    [Fact]
    public void Defaults_pass_and_mean_page_1_of_20()
    {
        PageQuery query = new(null, null);

        _validator.Validate(query).IsValid.ShouldBeTrue();
        query.PageOrDefault.ShouldBe(1);
        query.PageSizeOrDefault.ShouldBe(CatalogRules.DefaultPageSize);
        query.Skip.ShouldBe(0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(CatalogRules.MaxPageSize)]
    public void Page_size_within_limits_passes(int pageSize)
    {
        _validator.Validate(new PageQuery(1, pageSize)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(CatalogRules.MaxPageSize + 1)]
    public void Page_size_outside_limits_fails(int pageSize)
    {
        _validator.Validate(new PageQuery(1, pageSize)).IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(CatalogRules.MaxPage + 1)]
    public void Page_outside_limits_fails(int page)
    {
        _validator.Validate(new PageQuery(page, 10)).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Skip_is_previous_pages_times_page_size()
    {
        new PageQuery(3, 25).Skip.ShouldBe(50);
    }
}
