using TicketRush.BuildingBlocks.Markets;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Markets;

// One flag, two answers: Markets:{code}:Features decides per market, through the "Market" feature filter.
public sealed class MarketFeatureFlagTests(PostgresFixture postgres) : IntegrationTest(postgres, new Dictionary<string, string?>
{
    ["Markets:IN:Features:WaitingRoom"] = "true",
    ["Markets:UK:Features:WaitingRoom"] = "false",
})
{
    private static readonly Uri WaitingRoomUri = new(TestPipelineStartupFilter.WaitingRoomPath, UriKind.Relative);

    [Theory]
    [InlineData("IN", "on")]
    [InlineData("UK", "off")]
    public async Task Same_flag_is_on_in_one_market_and_off_in_another(string market, string expected)
    {
        string state = await GetWaitingRoomAsync(market);

        state.ShouldBe(expected);
    }

    private async Task<string> GetWaitingRoomAsync(string market)
    {
        using HttpClient client = Factory.CreateClient();
        client.DefaultRequestHeaders.Remove(MarketResolutionOptions.HeaderName);
        client.DefaultRequestHeaders.Add(MarketResolutionOptions.HeaderName, market);

        return await client.GetStringAsync(WaitingRoomUri, CancellationToken);
    }
}
