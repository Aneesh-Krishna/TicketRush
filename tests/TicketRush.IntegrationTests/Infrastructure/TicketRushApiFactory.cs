using System.Globalization;
using System.Security.Cryptography;

using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

using Serilog.Core;

using TicketRush.BuildingBlocks.Email;
using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.IntegrationTests.Infrastructure;

/// <summary>
/// Runs the real Api in memory against the test container. Each test gets its own factory (see
/// <see cref="IntegrationTest"/>), so each test also gets its own <see cref="TimeProvider"/> clock.
/// </summary>
/// <param name="settings">Extra configuration, applied last. A <c>null</c> value removes a setting (to test missing config).</param>
public sealed class TicketRushApiFactory(string connectionString, IReadOnlyDictionary<string, string?>? settings = null)
    : WebApplicationFactory<Program>
{
    public const string EnvironmentName = "Testing";

    /// <summary>The port public traffic arrives on (what the load balancer forwards to).</summary>
    public const int PublicPort = 8080;

    /// <summary>The internal port the health probes answer on (HealthEndpoints:ManagementPort).</summary>
    public const int ManagementPort = 8081;

    /// <summary>The browser origin the tests configure in Cors:AllowedOrigins.</summary>
    public const string AllowedOrigin = "https://app.ticketrush.test";

    /// <summary>Fixed start time, so tests are deterministic. Move it with <c>TimeProvider.Advance(...)</c>.</summary>
    public static readonly DateTimeOffset StartTime = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    /// <summary>The access tokens' iss and aud in tests.</summary>
    public const string JwtIssuer = "https://ticketrush.test/identity";
    public const string JwtAudience = "ticketrush-api-test";

    /// <summary>
    /// The ES256 signing key (EC P-256 private key, PEM), new for every test run so no key is ever committed. Tests
    /// use it to forge tokens the Api must accept or refuse.
    /// </summary>
    public static string JwtSigningKeyPem { get; } = NewSigningKeyPem();

    /// <summary>The one return URL the tests allow for Google sign-in (Identity:Google:AllowedReturnUrls).</summary>
    public const string GoogleReturnUrl = AllowedOrigin + "/auth/google";

    /// <summary>The OTP HMAC pepper (32 random bytes, Base64), new for every test run.</summary>
    public static string OtpPepper { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// The market every client from <c>CreateClient</c> sends in X-Market, so tests that aren't about markets don't have to.
    /// Market tests remove it (<c>client.DefaultRequestHeaders.Remove(MarketResolutionOptions.HeaderName)</c>).
    /// </summary>
    public const string DefaultMarket = "IN";

    public FakeTimeProvider TimeProvider { get; } = new(StartTime);

    // Started only by the tests that sign in with Google; most tests never touch it.
    private readonly Lazy<FakeOidcProvider> _oidc = new(() => new FakeOidcProvider());

    /// <summary>The fake Google. The Api's OIDC back channel always goes here, so no test can ever call the real one.</summary>
    public FakeOidcProvider Oidc => _oidc.Value;

    /// <summary>Every log event the Api writes, after PII masking.</summary>
    public InMemoryLogSink Logs { get; } = new();

    /// <summary>Every email the Api "sent". Nothing reaches an SMTP server in tests.</summary>
    public InMemoryEmailSender Emails { get; } = new();

    /// <summary>A client whose requests arrive on the management port, where /health and /alive answer.</summary>
    public HttpClient CreateManagementClient()
    {
        HttpClient client = CreateClient();
        client.DefaultRequestHeaders.Add(TestPipelineStartupFilter.LocalPortHeader, ManagementPort.ToString(CultureInfo.InvariantCulture));
        return client;
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Add(MarketResolutionOptions.HeaderName, DefaultMarket);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);

        // UseSetting (not ConfigureAppConfiguration) so the values exist before Program.cs reads them,
        // which the Aspire client integrations do while services are being registered.
        Dictionary<string, string?> effective = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ConnectionStrings:ticketrush"] = connectionString,

            // Stubs: the Api needs these connection strings to start, but no test talks to these services.
            // Port 1 has no listener, so nothing is sent to a real Seq/Redis/RabbitMQ on the dev machine.
            ["ConnectionStrings:seq"] = "http://127.0.0.1:1",
            ["ConnectionStrings:redis"] = "127.0.0.1:1",
            ["ConnectionStrings:rabbitmq"] = "amqp://127.0.0.1:1",

            // Required by EmailOptions validation; never used, because InMemoryEmailSender replaces the SMTP sender.
            ["Email:SmtpHost"] = "127.0.0.1",
            ["Email:SmtpPort"] = "1",

            // Where account-email links point (the web app). Tests read userId and token from these links.
            ["Identity:Links:AppBaseUrl"] = AllowedOrigin,

            // Access tokens: a throwaway key, and an issuer/audience different from appsettings.json's.
            ["Identity:Jwt:SigningKey"] = JwtSigningKeyPem,
            ["Identity:Jwt:Issuer"] = JwtIssuer,
            ["Identity:Jwt:Audience"] = JwtAudience,

            // OTP hashes: a throwaway pepper, new every run.
            ["Identity:Otp:Pepper"] = OtpPepper,

            // Google sign-in: fake client credentials (startup requires them) and the one allowed return URL. The
            // fake issuer's MetadataAddress is set only by the Google tests (Identity:Google:MetadataAddress).
            ["Identity:Google:ClientId"] = FakeOidcProvider.ClientId,
            ["Identity:Google:ClientSecret"] = FakeOidcProvider.ClientSecret,
            ["Identity:Google:AllowedReturnUrls:0"] = GoogleReturnUrl,

            // Seq isn't running in tests; its health check would make /health report Unhealthy.
            ["Aspire:Seq:DisableHealthChecks"] = "true",

            // "Testing" is not Development, so the Api serves the probes only on this port, as in production.
            ["HealthEndpoints:ManagementPort"] = ManagementPort.ToString(CultureInfo.InvariantCulture),

            // One allowed browser origin, so CORS tests can compare an allowed and a disallowed origin.
            ["Cors:AllowedOrigins:0"] = AllowedOrigin,
        };

        foreach ((string key, string? value) in settings ?? new Dictionary<string, string?>())
        {
            effective[key] = value;
        }

        // A null value is not set at all. (Setting it to null would bind as an empty string, and as an empty
        // entry in a list such as Cors:AllowedOrigins, instead of "missing".)
        foreach ((string key, string? value) in effective.Where(setting => setting.Value is not null))
        {
            builder.UseSetting(key, value);
        }

        // ConfigureTestServices runs after Program.cs registered its services, so it can replace them.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(TimeProvider);

            services.AddSingleton<ILogEventSink>(Logs);

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            services.AddSingleton<IStartupFilter, TestPipelineStartupFilter>();

            // Discovery, JWKS and token requests of the "google" OIDC handler go to the in-memory fake issuer.
            // Configure (not PostConfigure): the handler's own PostConfigure builds its HttpClient from this handler.
            services.Configure<OpenIdConnectOptions>("google", options => options.BackchannelHttpHandler = Oidc.Handler);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (_oidc.IsValueCreated)
        {
            await _oidc.Value.DisposeAsync();
        }
    }

    private static string NewSigningKeyPem()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return key.ExportPkcs8PrivateKeyPem();
    }
}
