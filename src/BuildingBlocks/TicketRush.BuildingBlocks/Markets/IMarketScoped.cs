namespace TicketRush.BuildingBlocks.Markets;

/// <summary>
/// An entity that belongs to one market (venues, events, orders...). In a DbContext that calls
/// <see cref="MarketModelBuilderExtensions.ApplyMarketQueryFilters{TContext}"/>, every query on it is filtered to the
/// current market, and <see cref="MarketSaveChangesInterceptor"/> stamps <see cref="MarketId"/> on insert and refuses
/// writes to another market's rows. Implement <see cref="MarketId"/> as a public property; its setter may be private
/// (the interceptor sets it through EF Core).
/// </summary>
public interface IMarketScoped
{
    /// <summary>The owning market's code, e.g. <c>IN</c>. Column <c>market_id</c>, 2 characters, required.</summary>
    string MarketId { get; }
}

/// <summary>
/// A DbContext whose market-scoped entities are filtered by market. <see cref="CurrentMarket"/> must be a public
/// property that reads the injected <see cref="IMarketContext"/>, e.g.
/// <c>public string? CurrentMarket => market.Current;</c>
/// </summary>
public interface IMarketScopedDbContext
{
    /// <summary>The market this context instance reads and writes. Null means none: queries return nothing.</summary>
    string? CurrentMarket { get; }
}
