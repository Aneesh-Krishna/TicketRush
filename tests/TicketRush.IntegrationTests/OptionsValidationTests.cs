using System.Security.Cryptography;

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

    [Theory]
    [InlineData("Identity:Google:ClientId", "ClientId")]
    [InlineData("Identity:Google:ClientSecret", "ClientSecret")]
    [InlineData("Identity:Google:AllowedReturnUrls:0", "AllowedReturnUrls")]
    public async Task Missing_google_setting_fails_at_startup(string key, string expected)
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            [key] = null,
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain(expected);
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

    [Fact]
    public async Task Missing_jwt_signing_key_fails_at_startup()
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Identity:Jwt:SigningKey"] = null,
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("Identity:Jwt:SigningKey is required");
    }

    [Theory]
    [InlineData(null)]                              // missing
    [InlineData("not base64 at all!")]              // not Base64
    [InlineData("c2hvcnQtcGVwcGVy")]                 // valid Base64, but 12 bytes (< 32)
    public async Task Missing_or_weak_otp_pepper_fails_at_startup_without_echoing_it(string? pepper)
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Identity:Otp:Pepper"] = pepper,
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("Identity:Otp:Pepper is required");
        if (pepper is not null)
        {
            error.Message.ShouldNotContain(pepper);
        }
    }

    [Fact]
    public async Task Jwt_signing_key_that_is_not_pem_fails_at_startup()
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Identity:Jwt:SigningKey"] = "super-secret-signing-key",
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("is not a PEM-encoded EC private key");
        error.Message.ShouldNotContain("super-secret-signing-key");
    }

    [Fact]
    public async Task Jwt_signing_key_on_another_curve_fails_at_startup()
    {
        using ECDsa p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);

        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Identity:Jwt:SigningKey"] = p384.ExportPkcs8PrivateKeyPem(),
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("must be on the P-256 curve");
    }

    [Fact]
    public async Task Jwt_signing_key_that_is_only_a_public_key_fails_at_startup()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Identity:Jwt:SigningKey"] = key.ExportSubjectPublicKeyInfoPem(),
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("is a public key");
    }

    [Fact]
    public async Task Jwt_signing_key_that_is_rsa_fails_at_startup()
    {
        using RSA rsa = RSA.Create(2048);

        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Identity:Jwt:SigningKey"] = rsa.ExportPkcs8PrivateKeyPem(),
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("is not a PEM-encoded EC private key");
    }

    [Theory]
    [InlineData("Identity:Jwt:Issuer")]
    [InlineData("Identity:Jwt:Audience")]
    public async Task Missing_jwt_issuer_or_audience_fails_at_startup(string setting)
    {
        // appsettings.json sets both, so blank them rather than remove them.
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            [setting] = "",
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain(setting.Split(':')[^1]);
    }

    [Theory]
    [InlineData("Identity:Jwt:AccessTokenLifetime", "00:00:30")]
    [InlineData("Identity:Jwt:AccessTokenLifetime", "02:00:00")]
    [InlineData("Identity:Jwt:RefreshTokenLifetime", "00:30:00")]
    public async Task Out_of_range_jwt_lifetime_fails_at_startup(string setting, string value)
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            [setting] = value,
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain(setting.Split(':')[^1]);
    }

    [Theory]
    [InlineData("Markets:IN:Currency", "inr", "Markets:IN:Currency")]
    [InlineData("Markets:IN:Currency", "RUPEE", "Markets:IN:Currency")]
    [InlineData("Markets:UK:TimeZone", "Mars/Olympus_Mons", "Markets:UK:TimeZone")]
    [InlineData("Markets:US:MaxTicketsPerOrder", "0", "Markets:US:MaxTicketsPerOrder")]
    [InlineData("Markets:US:MaxTicketsPerOrder", "51", "Markets:US:MaxTicketsPerOrder")]
    public async Task Invalid_market_setting_fails_at_startup_naming_the_market(string key, string value, string expected)
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?> { [key] = value });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain(expected);
    }

    [Fact]
    public async Task New_market_without_settings_fails_at_startup()
    {
        // A market exists as soon as its section does; every one is validated, not just the first one used.
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Markets:DE:Currency"] = "EUR",
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("Markets:DE:TimeZone");
        error.Message.ShouldContain("Markets:DE:MaxTicketsPerOrder");
    }

    [Fact]
    public async Task Malformed_market_code_fails_at_startup()
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["Markets:india:Currency"] = "INR",
            ["Markets:india:TimeZone"] = "Asia/Kolkata",
            ["Markets:india:MaxTicketsPerOrder"] = "10",
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("Markets:india is not a valid market code");
    }

    [Fact]
    public async Task Host_mapped_to_unknown_market_fails_at_startup()
    {
        await using TicketRushApiFactory factory = new(postgres.ConnectionString, new Dictionary<string, string?>
        {
            ["MarketResolution:Hosts:de.ticketrush.test"] = "DE",
        });

        OptionsValidationException error = Should.Throw<OptionsValidationException>(() => factory.CreateClient());

        error.Message.ShouldContain("MarketResolution:Hosts:de.ticketrush.test points at 'DE'");
    }
}
