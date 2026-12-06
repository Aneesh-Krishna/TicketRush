using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using TicketRush.BuildingBlocks.Markets;
using TicketRush.BuildingBlocks.Persistence;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Markets;

/// <summary>
/// The market query filter (reads) and the MarketId interceptor (writes), on real Postgres. No module has a
/// market-scoped entity yet, so this uses a test-only DbContext, registered with the modules' own
/// <c>AddModuleDbContext</c>: same interceptors, same scoped <see cref="IMarketContext"/>. It lives in a database of
/// its own in the shared container, so it never touches the Api's schema or Respawn's table list.
/// </summary>
public sealed class MarketDataIsolationTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string DatabaseName = "ticketrush_market_tests";

    private NpgsqlDataSource _dataSource = null!;
    private ServiceProvider _services = null!;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await EnsureDatabaseExistsAsync();

        _dataSource = NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(postgres.AdminConnectionString) { Database = DatabaseName }.ConnectionString);

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(_dataSource);
        services.AddModuleDbContext<MarketTestDbContext>(MarketTestDbContext.Schema);
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

        // Creates the schema the first time; a no-op afterwards.
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MarketTestDbContext>().Database.EnsureCreatedAsync(CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await _dataSource.DisposeAsync();
    }

    [Fact]
    public async Task Market_A_data_is_invisible_from_market_B()
    {
        Guid inItem = await InsertAsync("IN");
        Guid ukItem = await InsertAsync("UK");

        // Both contexts share one cached model. Had the filter captured a market value, both would see the same rows.
        (await VisibleIdsAsync("UK", inItem, ukItem)).ShouldBe([ukItem]);
        (await VisibleIdsAsync("IN", inItem, ukItem)).ShouldBe([inItem]);
    }

    [Fact]
    public async Task Find_by_key_does_not_cross_markets()
    {
        Guid inItem = await InsertAsync("IN");

        await using AsyncServiceScope scope = ScopeFor("UK");
        MarketTestDbContext db = Db(scope);

        // FindAsync goes through the query filter too when the entity isn't tracked yet.
        (await db.Items.FindAsync([inItem], CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task No_market_sees_no_rows()
    {
        Guid inItem = await InsertAsync("IN");

        await using AsyncServiceScope scope = _services.CreateAsyncScope(); // no market set
        bool any = await Db(scope).Items.AnyAsync(item => item.Id == inItem, CancellationToken);

        any.ShouldBeFalse();
    }

    [Fact]
    public async Task Ignoring_the_named_filter_sees_every_market()
    {
        Guid inItem = await InsertAsync("IN");
        Guid ukItem = await InsertAsync("UK");

        await using AsyncServiceScope scope = ScopeFor("UK");
        List<Guid> ids = await Db(scope).Items
            .IgnoreQueryFilters([MarketModelBuilderExtensions.FilterName])
            .Where(item => item.Id == inItem || item.Id == ukItem)
            .Select(item => item.Id)
            .ToListAsync(CancellationToken);

        ids.ShouldBe([inItem, ukItem], ignoreOrder: true);
    }

    [Fact]
    public async Task Insert_stamps_the_current_market()
    {
        Guid id = await InsertAsync("UK");

        await using AsyncServiceScope scope = ScopeFor("UK");
        MarketTestItem saved = await Db(scope).Items.SingleAsync(item => item.Id == id, CancellationToken);

        saved.MarketId.ShouldBe("UK");
    }

    [Fact]
    public async Task Insert_for_another_market_throws_and_writes_nothing()
    {
        Guid id = Guid.NewGuid();

        await using (AsyncServiceScope scope = ScopeFor("UK"))
        {
            MarketTestDbContext db = Db(scope);
            db.Items.Add(new MarketTestItem { Id = id, Name = "smuggled", MarketId = "IN" });

            await Should.ThrowAsync<CrossMarketWriteException>(() => db.SaveChangesAsync(CancellationToken));
        }

        (await CountEverywhereAsync(id)).ShouldBe(0);
    }

    [Fact]
    public async Task Insert_without_a_market_throws()
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        MarketTestDbContext db = Db(scope);
        db.Items.Add(new MarketTestItem { Id = Guid.NewGuid(), Name = "orphan" });

        await Should.ThrowAsync<CrossMarketWriteException>(() => db.SaveChangesAsync(CancellationToken));
    }

    [Fact]
    public async Task Cross_market_update_throws_and_changes_nothing()
    {
        Guid inItem = await InsertAsync("IN");

        await using (AsyncServiceScope scope = ScopeFor("UK"))
        {
            MarketTestDbContext db = Db(scope);

            // The realistic way to get hold of another market's row: an admin query that turned the filter off.
            MarketTestItem item = await db.Items
                .IgnoreQueryFilters([MarketModelBuilderExtensions.FilterName])
                .SingleAsync(i => i.Id == inItem, CancellationToken);
            item.Name = "renamed from UK";

            CrossMarketWriteException error = await Should.ThrowAsync<CrossMarketWriteException>(() => db.SaveChangesAsync(CancellationToken));
            error.Message.ShouldContain("market IN while working in market UK");
        }

        await using AsyncServiceScope check = ScopeFor("IN");
        (await Db(check).Items.SingleAsync(i => i.Id == inItem, CancellationToken)).Name.ShouldBe("original");
    }

    [Fact]
    public async Task Cross_market_update_of_an_attached_row_throws()
    {
        Guid inItem = await InsertAsync("IN");

        await using AsyncServiceScope scope = ScopeFor("UK");
        MarketTestDbContext db = Db(scope);
        db.Items.Update(new MarketTestItem { Id = inItem, Name = "overwritten", MarketId = "IN" });

        await Should.ThrowAsync<CrossMarketWriteException>(() => db.SaveChangesAsync(CancellationToken));
    }

    [Fact]
    public async Task Cross_market_delete_throws()
    {
        Guid inItem = await InsertAsync("IN");

        await using (AsyncServiceScope scope = ScopeFor("UK"))
        {
            MarketTestDbContext db = Db(scope);
            db.Items.Remove(new MarketTestItem { Id = inItem, MarketId = "IN" });

            await Should.ThrowAsync<CrossMarketWriteException>(() => db.SaveChangesAsync(CancellationToken));
        }

        (await CountEverywhereAsync(inItem)).ShouldBe(1);
    }

    [Fact]
    public async Task Moving_a_row_to_another_market_throws()
    {
        Guid inItem = await InsertAsync("IN");

        await using AsyncServiceScope scope = ScopeFor("IN");
        MarketTestDbContext db = Db(scope);
        MarketTestItem item = await db.Items.SingleAsync(i => i.Id == inItem, CancellationToken);
        item.MarketId = "UK";

        await Should.ThrowAsync<CrossMarketWriteException>(() => db.SaveChangesAsync(CancellationToken));
    }

    [Fact]
    public async Task Same_market_update_succeeds()
    {
        Guid inItem = await InsertAsync("IN");

        await using (AsyncServiceScope scope = ScopeFor("IN"))
        {
            MarketTestDbContext db = Db(scope);
            (await db.Items.SingleAsync(i => i.Id == inItem, CancellationToken)).Name = "renamed";
            await db.SaveChangesAsync(CancellationToken);
        }

        await using AsyncServiceScope check = ScopeFor("IN");
        (await Db(check).Items.SingleAsync(i => i.Id == inItem, CancellationToken)).Name.ShouldBe("renamed");
    }

    private AsyncServiceScope ScopeFor(string market)
    {
        AsyncServiceScope scope = _services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MarketContext>().SetCurrent(market);
        return scope;
    }

    private static MarketTestDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<MarketTestDbContext>();

    private async Task<Guid> InsertAsync(string market)
    {
        await using AsyncServiceScope scope = ScopeFor(market);
        MarketTestDbContext db = Db(scope);
        MarketTestItem item = new() { Id = Guid.NewGuid(), Name = "original" }; // MarketId left empty: the interceptor sets it
        db.Items.Add(item);
        await db.SaveChangesAsync(CancellationToken);
        return item.Id;
    }

    private async Task<List<Guid>> VisibleIdsAsync(string market, params Guid[] ids)
    {
        await using AsyncServiceScope scope = ScopeFor(market);
        return await Db(scope).Items.Where(item => ids.Contains(item.Id)).Select(item => item.Id).ToListAsync(CancellationToken);
    }

    private async Task<int> CountEverywhereAsync(Guid id)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        return await Db(scope).Items.IgnoreQueryFilters().CountAsync(item => item.Id == id, CancellationToken);
    }

    // CREATE DATABASE has no IF NOT EXISTS. Test classes run in parallel but this one class is the only user, and its
    // tests run one at a time, so check-then-create can't race.
    private async Task EnsureDatabaseExistsAsync()
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(postgres.AdminConnectionString, CancellationToken);

        await using NpgsqlCommand exists = new("SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @name)", connection);
        exists.Parameters.AddWithValue("name", DatabaseName);
        if ((bool)(await exists.ExecuteScalarAsync(CancellationToken))!)
        {
            return;
        }

        // A constant name, not input: identifiers can't be parameters.
        await using NpgsqlCommand create = new($"CREATE DATABASE {DatabaseName}", connection);
        await create.ExecuteNonQueryAsync(CancellationToken);
    }
}

/// <summary>A market-scoped entity, shaped like the modules' will be.</summary>
internal sealed class MarketTestItem : IMarketScoped
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public string MarketId { get; set; } = "";
}

/// <summary>Wired exactly as a module context should be: IMarketContext injected, CurrentMarket, ApplyMarketQueryFilters last.</summary>
internal sealed class MarketTestDbContext(DbContextOptions<MarketTestDbContext> options, IMarketContext market)
    : DbContext(options), IMarketScopedDbContext
{
    public const string Schema = "market_tests";

    public string? CurrentMarket => market.Current;

    public DbSet<MarketTestItem> Items => Set<MarketTestItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<MarketTestItem>().Property(item => item.Name).HasMaxLength(100);
        modelBuilder.ApplyMarketQueryFilters(this);
    }
}
