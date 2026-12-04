using TicketRush.BuildingBlocks.Correlation;

namespace TicketRush.BuildingBlocks.Tests;

public sealed class CorrelationIdTests
{
    [Theory]
    [InlineData("a")]
    [InlineData("abc-123-XYZ")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")] // 64
    public void IsValid_accepts_short_alphanumeric_with_hyphens(string value)
    {
        CorrelationId.IsValid(value).ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")] // 65
    [InlineData("has space")]
    [InlineData("under_score")]
    [InlineData("line\nbreak")]
    [InlineData("trailing-newline\n")]
    [InlineData("crlf\r\nX-Injected: 1")]
    [InlineData("ünïcode")]
    [InlineData("١٢٣")] // Arabic-Indic digits: \d would accept these, [0-9] does not
    public void IsValid_rejects_everything_else(string? value)
    {
        CorrelationId.IsValid(value).ShouldBeFalse();
    }

    [Fact]
    public void NewId_is_valid_and_unique()
    {
        string first = CorrelationId.NewId();
        string second = CorrelationId.NewId();

        CorrelationId.IsValid(first).ShouldBeTrue();
        first.ShouldNotBe(second);
    }
}
