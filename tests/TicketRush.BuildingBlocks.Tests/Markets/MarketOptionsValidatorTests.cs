using Microsoft.Extensions.Options;

using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.BuildingBlocks.Tests.Markets;

public sealed class MarketOptionsValidatorTests
{
    private readonly MarketOptionsValidator _validator = new(new MarketRegistry(["IN", "UK"]));

    [Fact]
    public void Valid_settings_pass()
    {
        _validator.Validate("IN", Valid()).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(MarketOptions.MinTicketsPerOrder)]
    [InlineData(MarketOptions.MaxTicketsPerOrderLimit)]
    public void Max_tickets_at_the_limits_passes(int max)
    {
        MarketOptions options = Valid();
        options.MaxTicketsPerOrder = max;

        _validator.Validate("IN", options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("inr")]
    [InlineData("IN")]
    [InlineData("INRS")]
    public void Bad_currency_fails_naming_the_key(string currency)
    {
        MarketOptions options = Valid();
        options.Currency = currency;

        ShouldFailWith(_validator.Validate("UK", options), "Markets:UK:Currency");
    }

    [Theory]
    [InlineData("")]
    [InlineData("Nowhere/Special")]
    public void Unknown_time_zone_fails_naming_the_key(string timeZone)
    {
        MarketOptions options = Valid();
        options.TimeZone = timeZone;

        ShouldFailWith(_validator.Validate("IN", options), "Markets:IN:TimeZone");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(MarketOptions.MaxTicketsPerOrderLimit + 1)]
    public void Max_tickets_out_of_range_fails_naming_the_key(int max)
    {
        MarketOptions options = Valid();
        options.MaxTicketsPerOrder = max;

        ShouldFailWith(_validator.Validate("IN", options), "Markets:IN:MaxTicketsPerOrder");
    }

    [Fact]
    public void Unnamed_instance_fails_explaining_how_to_read_market_settings()
    {
        ShouldFailWith(_validator.Validate(Options.DefaultName, Valid()), "IOptionsMonitor<MarketOptions>.Get(marketCode)");
    }

    [Theory]
    [InlineData("india")]
    [InlineData("in")]
    public void Malformed_market_code_fails_naming_the_section(string name)
    {
        ShouldFailWith(_validator.Validate(name, Valid()), $"Markets:{name} is not a valid market code");
    }

    [Fact]
    public void Name_that_is_not_a_configured_market_fails()
    {
        ShouldFailWith(_validator.Validate("US", Valid()), "'US' is not a configured market");
    }

    [Fact]
    public void GetTimeZone_resolves_the_IANA_id()
    {
        Valid().GetTimeZone().ShouldNotBeNull();
    }

    [Theory]
    [InlineData("WaitingRoom", true)]
    [InlineData("waitingroom", true)]
    [InlineData("Presale", false)]   // set to false
    [InlineData("Missing", false)]   // not mentioned
    public void IsFeatureEnabled_is_on_only_when_set_to_true(string feature, bool expected)
    {
        MarketOptions options = Valid();
        options.Features["WaitingRoom"] = true;
        options.Features["Presale"] = false;

        options.IsFeatureEnabled(feature).ShouldBe(expected);
    }

    private static MarketOptions Valid() => new() { Currency = "INR", TimeZone = "Asia/Kolkata", MaxTicketsPerOrder = 10 };

    private static void ShouldFailWith(ValidateOptionsResult result, string expected)
    {
        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain(expected);
    }
}
