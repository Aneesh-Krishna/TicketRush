using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.BuildingBlocks.Tests.Markets;

public sealed class MarketContextTests
{
    [Fact]
    public void Current_is_null_until_set()
    {
        new MarketContext().Current.ShouldBeNull();
    }

    [Fact]
    public void SetCurrent_sets_the_market()
    {
        MarketContext context = new();

        context.SetCurrent("IN");

        context.Current.ShouldBe("IN");
    }

    [Fact]
    public void SetCurrent_with_the_same_market_again_is_allowed()
    {
        MarketContext context = new();
        context.SetCurrent("IN");

        context.SetCurrent("IN");

        context.Current.ShouldBe("IN");
    }

    [Fact]
    public void SetCurrent_with_another_market_throws()
    {
        MarketContext context = new();
        context.SetCurrent("IN");

        Should.Throw<InvalidOperationException>(() => context.SetCurrent("UK"));
        context.Current.ShouldBe("IN");
    }

    [Theory]
    [InlineData("")]
    [InlineData("in")]
    [InlineData("IND")]
    [InlineData("I1")]
    public void SetCurrent_with_a_malformed_code_throws(string code)
    {
        Should.Throw<ArgumentException>(() => new MarketContext().SetCurrent(code));
    }
}
