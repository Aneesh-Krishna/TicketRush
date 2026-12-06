namespace TicketRush.BuildingBlocks.Markets;

/// <summary>
/// The market (tenant) the current unit of work runs in: one HTTP request, or one background job. Scoped, so every
/// service in a request sees the same market. Read it; only <see cref="MarketResolutionMiddleware"/> (or a background
/// job, through <see cref="MarketContext.SetCurrent"/>) sets it.
/// </summary>
public interface IMarketContext
{
    /// <summary>
    /// The market code, e.g. <c>IN</c>, always as configured under <c>Markets</c>. Null when nothing set one (the
    /// migrator, design-time tools, or work outside a request). Null fails closed: market-scoped queries return no
    /// rows and market-scoped writes throw.
    /// </summary>
    string? Current { get; }
}

/// <summary>
/// The scoped <see cref="IMarketContext"/>. Resolve this concrete type only where the market is decided: the
/// middleware, or a background job that works for one market. Everything else depends on <see cref="IMarketContext"/>.
/// </summary>
public sealed class MarketContext : IMarketContext
{
    public string? Current { get; private set; }

    /// <summary>Sets the market for this scope. Set once: a scope never switches market halfway through.</summary>
    /// <exception cref="ArgumentException">The code is not a well-formed market code.</exception>
    /// <exception cref="InvalidOperationException">A different market was already set for this scope.</exception>
    public void SetCurrent(string marketCode)
    {
        if (!MarketCode.IsWellFormed(marketCode))
        {
            throw new ArgumentException($"A market code is {MarketCode.Length} upper-case letters, e.g. IN.", nameof(marketCode));
        }

        if (Current is not null && !string.Equals(Current, marketCode, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"This scope already runs in market {Current} and can't switch to {marketCode}. Create a new scope for another market.");
        }

        Current = marketCode;
    }
}
