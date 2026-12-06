using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;

using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.BuildingBlocks.Tests.Markets;

// Through the real registration (AddMarkets) and the real FeatureManager, with in-memory configuration.
public sealed class MarketFeatureFilterTests : IDisposable
{
    private readonly ServiceProvider _services;

    public MarketFeatureFilterTests()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Markets:IN:Currency"] = "INR",
            ["Markets:IN:TimeZone"] = "Asia/Kolkata",
            ["Markets:IN:MaxTicketsPerOrder"] = "10",
            ["Markets:IN:Features:WaitingRoom"] = "true",
            ["Markets:UK:Currency"] = "GBP",
            ["Markets:UK:TimeZone"] = "Europe/London",
            ["Markets:UK:MaxTicketsPerOrder"] = "8",
            ["Markets:UK:Features:WaitingRoom"] = "false",
            ["Markets:US:Currency"] = "USD",
            ["Markets:US:TimeZone"] = "America/New_York",
            ["Markets:US:MaxTicketsPerOrder"] = "8",
            ["FeatureManagement:WaitingRoom:EnabledFor:0:Name"] = MarketFeatureFilter.Alias,
        }).Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton(configuration);
        services.AddMarkets(configuration);
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public void Dispose() => _services.Dispose();

    [Theory]
    [InlineData("IN", true)]
    [InlineData("UK", false)]
    [InlineData("US", false)] // the market doesn't mention the flag
    public async Task Flag_follows_the_current_market(string market, bool expected)
    {
        (await IsWaitingRoomEnabledAsync(market)).ShouldBe(expected);
    }

    [Fact]
    public async Task Flag_is_off_without_a_market()
    {
        (await IsWaitingRoomEnabledAsync(market: null)).ShouldBeFalse();
    }

    [Fact]
    public async Task Undeclared_flag_is_off_even_in_a_market()
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MarketContext>().SetCurrent("IN");

        bool enabled = await scope.ServiceProvider.GetRequiredService<IFeatureManagerSnapshot>()
            .IsEnabledAsync("NotDeclared", TestContext.Current.CancellationToken);

        enabled.ShouldBeFalse();
    }

    private async Task<bool> IsWaitingRoomEnabledAsync(string? market)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        if (market is not null)
        {
            scope.ServiceProvider.GetRequiredService<MarketContext>().SetCurrent(market);
        }

        return await scope.ServiceProvider.GetRequiredService<IFeatureManagerSnapshot>()
            .IsEnabledAsync(MarketFeatures.WaitingRoom, TestContext.Current.CancellationToken);
    }
}
