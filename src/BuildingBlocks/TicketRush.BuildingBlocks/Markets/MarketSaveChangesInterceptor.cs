using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TicketRush.BuildingBlocks.Markets;

/// <summary>
/// The write side of market isolation (the query filter is the read side). Before every SaveChanges, for each
/// <see cref="IMarketScoped"/> entity being saved:
/// <list type="bullet">
/// <item>insert: stamps <c>MarketId</c> with the context's market. A different market already set: throws;</item>
/// <item>update or delete: the row must belong to the context's market, and <c>MarketId</c> must not change.
/// Otherwise throws (a row loaded with IgnoreQueryFilters, or attached by hand, from another market);</item>
/// <item>no market on the context: throws. Writing market data needs a market.</item>
/// </list>
/// Nothing is written when it throws: the check runs before EF Core sends any command. Stateless, so one instance
/// serves every DbContext (registered by AddModuleDbContext); the market comes from the context being saved.
/// </summary>
internal sealed class MarketSaveChangesInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Enforce(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Enforce(eventData.Context);
        return ValueTask.FromResult(result);
    }

    internal static void Enforce(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        string? market = (context as IMarketScopedDbContext)?.CurrentMarket;

        // Entries() runs DetectChanges first, so changes made to tracked entities since loading are seen here.
        foreach (EntityEntry<IMarketScoped> entry in context.ChangeTracker.Entries<IMarketScoped>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            string entityName = entry.Metadata.DisplayName();
            if (market is null)
            {
                throw new CrossMarketWriteException($"Can't save {entityName}: no market is set for this unit of work.");
            }

            PropertyEntry marketId = entry.Property(nameof(IMarketScoped.MarketId));
            string? current = marketId.CurrentValue as string;

            if (entry.State == EntityState.Added)
            {
                if (string.IsNullOrEmpty(current))
                {
                    marketId.CurrentValue = market;
                }
                else if (!string.Equals(current, market, StringComparison.Ordinal))
                {
                    throw new CrossMarketWriteException($"Can't insert {entityName} for market {current} while working in market {market}.");
                }

                continue;
            }

            string? original = marketId.OriginalValue as string;
            if (!string.Equals(original, market, StringComparison.Ordinal) || !string.Equals(current, market, StringComparison.Ordinal))
            {
                throw new CrossMarketWriteException(
                    $"Can't {(entry.State == EntityState.Deleted ? "delete" : "update")} {entityName} of market {original} while working in market {market}.");
            }
        }
    }
}

/// <summary>A write that would cross markets. Always a bug in our code, so it surfaces as a 500 (and is logged).</summary>
public sealed class CrossMarketWriteException : InvalidOperationException
{
    public CrossMarketWriteException()
    {
    }

    public CrossMarketWriteException(string message)
        : base(message)
    {
    }

    public CrossMarketWriteException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
