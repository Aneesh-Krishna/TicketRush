using Microsoft.Extensions.Options;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

// Settings are validated when the host starts (ValidateOnStart), so bad config stops the deploy
// instead of failing on the first request that needs it.
public sealed class OptionsValidationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Missing_management_port_fails_at_startup()
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["HealthEndpoints:ManagementPort"] = null,
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("HealthEndpoints:ManagementPort is required outside Development.");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    public async Task Out_of_range_management_port_fails_at_startup(string port)
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["HealthEndpoints:ManagementPort"] = port,
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("ManagementPort");
    }

    [Fact]
    public async Task Negative_slow_command_threshold_fails_at_startup()
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Database:SlowCommandThresholdMs"] = "-1",
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("SlowCommandThresholdMs");
    }
}
