using System.Linq.Expressions;
using System.Reflection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace TicketRush.BuildingBlocks.Markets;

public static class MarketModelBuilderExtensions
{
    /// <summary>
    /// The query filter's name (EF Core 10 named filters). Turn off only this filter, keeping any others, with
    /// <c>.IgnoreQueryFilters([MarketModelBuilderExtensions.FilterName])</c>; only cross-market admin work should.
    /// </summary>
    public const string FilterName = "Market";

    /// <summary>
    /// For every <see cref="IMarketScoped"/> entity in the model: a named query filter
    /// <c>e =&gt; e.MarketId == context.CurrentMarket</c>, and the <c>MarketId</c> column (2 characters, required).
    /// Call it last in <c>OnModelCreating</c>, after the entities are configured: <c>modelBuilder.ApplyMarketQueryFilters(this);</c>
    /// </summary>
    /// <remarks>
    /// <para>
    /// The trap this avoids: EF Core builds the model once per DbContext type and caches it, filters included. A filter
    /// that captured a value, e.g. <c>var market = _market.Current; HasQueryFilter(e =&gt; e.MarketId == market)</c>,
    /// would freeze the market of the first context ever created, and every later request, whatever its market, would
    /// see that market's data.
    /// </para>
    /// <para>
    /// The filter here instead reads a member of the context (<see cref="IMarketScopedDbContext.CurrentMarket"/>) through
    /// a reference to the context instance. EF Core recognizes that reference and, for every query, swaps in the
    /// context running the query, so the market becomes a SQL parameter read at execution time. It is the same
    /// expression the compiler builds for <c>e =&gt; e.MarketId == this.CurrentMarket</c> inside the context.
    /// </para>
    /// </remarks>
    public static ModelBuilder ApplyMarketQueryFilters<TContext>(this ModelBuilder modelBuilder, TContext context)
        where TContext : DbContext, IMarketScopedDbContext
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentNullException.ThrowIfNull(context);

        PropertyInfo currentMarketProperty = typeof(TContext).GetProperty(
                nameof(IMarketScopedDbContext.CurrentMarket), BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException(
                $"{typeof(TContext).Name} must implement {nameof(IMarketScopedDbContext.CurrentMarket)} as a public property.");

        // context.CurrentMarket, typed as TContext: a reference EF Core replaces with the querying context.
        Expression currentMarket = Expression.Property(Expression.Constant(context, typeof(TContext)), currentMarketProperty);

        // Filters go on the root of an inheritance hierarchy (EF Core applies them to derived types). Owned types are
        // part of their owner and are never queried alone.
        IMutableEntityType[] scoped = modelBuilder.Model.GetEntityTypes()
            .Where(entity => entity.BaseType is null && !entity.IsOwned())
            .Where(entity => entity.ClrType.IsAssignableTo(typeof(IMarketScoped)))
            .ToArray();

        foreach (IMutableEntityType entity in scoped)
        {
            ParameterExpression e = Expression.Parameter(entity.ClrType, "e");
            BinaryExpression body = Expression.Equal(Expression.Property(e, nameof(IMarketScoped.MarketId)), currentMarket);

            modelBuilder.Entity(entity.ClrType)
                .HasQueryFilter(FilterName, Expression.Lambda(body, e));

            modelBuilder.Entity(entity.ClrType)
                .Property(nameof(IMarketScoped.MarketId))
                .HasMaxLength(MarketCode.Length)
                .IsRequired();
        }

        return modelBuilder;
    }
}
