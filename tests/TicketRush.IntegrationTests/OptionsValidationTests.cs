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

    [Fact]
    public async Task Missing_account_link_base_url_fails_at_startup()
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Identity:Links:AppBaseUrl"] = null,
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("AppBaseUrl");
    }

    [Theory]
    [InlineData("/relative/path")]
    [InlineData("ftp://app.ticketrush.test")]
    [InlineData("https://app.ticketrush.test/?next=evil")]
    public async Task Invalid_account_link_base_url_fails_at_startup(string url)
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Identity:Links:AppBaseUrl"] = url,
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("AppBaseUrl");
    }

    [Theory]
    [InlineData("Identity:Tokens:PasswordReset", "00:00:01")]
    [InlineData("Identity:Tokens:PasswordReset", "2.00:00:00")]
    [InlineData("Identity:Tokens:EmailConfirmation", "30.00:00:00")]
    public async Task Out_of_range_token_lifetime_fails_at_startup(string key, string value)
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?> { [key] = value });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain(key.Split(':')[^1]);
    }

    [Theory]
    [InlineData("Email:SmtpHost", null)]
    [InlineData("Email:SmtpPort", "0")]
    [InlineData("Email:FromAddress", "not-an-email")]
    public async Task Invalid_email_settings_fail_at_startup(string key, string? value)
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?> { [key] = value });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain(key.Split(':')[1]);
    }
}
