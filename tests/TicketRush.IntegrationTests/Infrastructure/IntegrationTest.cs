using Microsoft.Extensions.Time.Testing;

namespace TicketRush.IntegrationTests.Infrastructure;

/// <summary>
/// Base class for integration tests. xUnit creates a new instance per test, so every test starts
/// with an empty database (Respawn), a fresh in-memory Api and its own fake clock.
/// </summary>
public abstract class IntegrationTest : IAsyncLifetime
{
    private readonly PostgresFixture _postgres;

    /// <param name="settings">Extra configuration for <see cref="Factory"/>, e.g. a higher rate limit for a class
    /// that makes many auth requests.</param>
    protected IntegrationTest(PostgresFixture postgres, IReadOnlyDictionary<string, string?>? settings = null)
    {
        _postgres = postgres;
        Factory = new TicketRushApiFactory(postgres.ConnectionString, settings);
    }

    protected TicketRushApiFactory Factory { get; }

    /// <summary>The Api's clock. Use <c>Time.Advance(...)</c> instead of sleeping.</summary>
    protected FakeTimeProvider Time => Factory.TimeProvider;

    /// <summary>A separate Api instance with extra settings (null removes one). Dispose it in the test.</summary>
    protected TicketRushApiFactory CreateFactory(IReadOnlyDictionary<string, string?> settings) =>
        new(_postgres.ConnectionString, settings);

    protected static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public virtual async ValueTask InitializeAsync() => await _postgres.ResetDatabaseAsync(CancellationToken);

    public virtual async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
