using Microsoft.Extensions.Configuration;

using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.BuildingBlocks.Tests.Markets;

public sealed class MarketRegistryTests
{
    private readonly MarketRegistry _registry = new(["UK", "IN", "US"]);

    [Fact]
    public void Codes_are_sorted()
    {
        _registry.Codes.ShouldBe(["IN", "UK", "US"]);
    }

    [Theory]
    [InlineData("IN", "IN")]
    [InlineData("in", "IN")]
    [InlineData("uK", "UK")]
    public void TryResolve_returns_the_configured_code_ignoring_case(string candidate, string expected)
    {
        _registry.TryResolve(candidate, out string? code).ShouldBeTrue();
        code.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XX")]
    [InlineData("IND")]
    [InlineData("IN ")]
    public void TryResolve_rejects_anything_not_configured(string? candidate)
    {
        _registry.TryResolve(candidate, out string? code).ShouldBeFalse();
        code.ShouldBeNull();
    }

    [Fact]
    public void FromConfiguration_reads_the_child_sections_of_Markets()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Markets:IN:Currency"] = "INR",
            ["Markets:UK:Currency"] = "GBP",
            ["MarketResolution:Hosts:x"] = "IN",
        }).Build();

        MarketRegistry.FromConfiguration(configuration).Codes.ShouldBe(["IN", "UK"]);
    }

    [Fact]
    public void FromConfiguration_with_no_markets_is_empty()
    {
        MarketRegistry.FromConfiguration(new ConfigurationBuilder().Build()).Codes.ShouldBeEmpty();
    }
}
