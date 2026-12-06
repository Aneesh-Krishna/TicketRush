using System.Diagnostics.CodeAnalysis;

namespace TicketRush.BuildingBlocks.Markets;

/// <summary>The shape of a market code: two upper-case ASCII letters, e.g. <c>IN</c>, <c>UK</c>, <c>US</c>.</summary>
public static class MarketCode
{
    /// <summary>Every market code has exactly this many characters. Also the database column length.</summary>
    public const int Length = 2;

    public static bool IsWellFormed([NotNullWhen(true)] string? value) =>
        value is { Length: Length } && value.All(char.IsAsciiLetterUpper);
}
