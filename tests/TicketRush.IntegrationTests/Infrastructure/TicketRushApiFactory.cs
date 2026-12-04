using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace TicketRush.IntegrationTests.Infrastructure;

/// <summary>
/// Runs the real Api in memory against the test container. Each test gets its own factory (see
/// <see cref="IntegrationTest"/>), so each test also gets its own <see cref="TimeProvider"/> clock.
/// </summary>
public sealed class TicketRushApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    public const string EnvironmentName = "Testing";

    /// <summary>Fixed start time, so tests are deterministic. Move it with <c>TimeProvider.Advance(...)</c>.</summary>
    public static readonly DateTimeOffset StartTime = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    public FakeTimeProvider TimeProvider { get; } = new(StartTime);

    /// <summary>Every DbContext the Api registers. Filled in when the host is built (first use of Services or CreateClient).</summary>
    public IReadOnlyList<Type> DbContextTypes { get; private set; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);

        // UseSetting (not ConfigureAppConfiguration) so the values exist before Program.cs reads them,
        // which the Aspire client integrations do while services are being registered.
        builder.UseSetting("ConnectionStrings:ticketrush", connectionString);

        // Stubs: the Api needs these connection strings to start, but no test talks to these services.
        // Port 1 has no listener, so nothing is sent to a real Seq/Redis/RabbitMQ on the dev machine.
        builder.UseSetting("ConnectionStrings:seq", "http://127.0.0.1:1");
        builder.UseSetting("ConnectionStrings:redis", "127.0.0.1:1");
        builder.UseSetting("ConnectionStrings:rabbitmq", "amqp://127.0.0.1:1");

        // Seq isn't running in tests; its health check would make /health report Unhealthy.
        builder.UseSetting("Aspire:Seq:DisableHealthChecks", "true");

        // ConfigureTestServices runs after Program.cs registered its services, so it can replace them.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(TimeProvider);

            DbContextTypes = services
                .Select(descriptor => descriptor.ServiceType)
                .Where(type => type.IsAssignableTo(typeof(DbContext)))
                .Distinct()
                .ToArray();
        });
    }
}
