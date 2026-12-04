using Microsoft.Extensions.DependencyInjection;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

// Guards the "no sleeps" rule: if the Api stopped resolving the fake clock, every expiry test would silently use real time.
public sealed class TimeProviderTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    [Fact]
    public void Api_time_provider_is_the_fake_clock_and_moves_only_when_advanced()
    {
        TimeProvider appClock = Factory.Services.GetRequiredService<TimeProvider>();

        appClock.ShouldBeSameAs(Time);
        appClock.GetUtcNow().ShouldBe(TicketRushApiFactory.StartTime);

        Time.Advance(TimeSpan.FromMinutes(15));

        appClock.GetUtcNow().ShouldBe(TicketRushApiFactory.StartTime.AddMinutes(15));
    }
}
