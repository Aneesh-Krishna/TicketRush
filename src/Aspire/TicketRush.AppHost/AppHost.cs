using System.Security.Cryptography;

using Aspire.Hosting.Publishing;

var builder = DistributedApplication.CreateBuilder(args);

// The two least-privilege database roles (created by postgres-init/02-roles-and-schemas.sh). Secret parameters:
// generated on first run and saved in this project's user secrets (Parameters:postgres-*-password), so they stay
// the same across runs. Set your own with `dotnet user-secrets set Parameters:postgres-app-password <value>`.
// Letters and digits only: the value is placed into a connection string as-is.
var migratorPassword = builder.AddParameter("postgres-migrator-password", StrongPassword(), secret: true, persist: true);
var appPassword = builder.AddParameter("postgres-app-password", StrongPassword(), secret: true, persist: true);

const string databaseName = "ticketrush";

// PostgreSQL 17 with pgvector. pg_stat_statements and auto_explain are preloaded so
// slow queries are visible from day one (see "Continuous query optimization" in the plan).
var postgres = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "pg17")
    .WithArgs(
        "-c", "shared_preload_libraries=pg_stat_statements,auto_explain",
        "-c", "pg_stat_statements.track=all",
        "-c", "auto_explain.log_min_duration=50ms",
        "-c", "auto_explain.log_analyze=on")
    // Read by the init script. It runs only when the data volume is new: after changing a password,
    // rerun the script (see its header) or delete the ticketrush-postgres-data volume.
    .WithEnvironment("TICKETRUSH_DATABASE", databaseName)
    .WithEnvironment("TICKETRUSH_MIGRATOR_PASSWORD", migratorPassword)
    .WithEnvironment("TICKETRUSH_APP_PASSWORD", appPassword)
    .WithInitFiles("./postgres-init")
    .WithDataVolume("ticketrush-postgres-data")
    .WithLifetime(ContainerLifetime.Persistent);

// The superuser's view of the database: health check and the dashboard's "ready" signal. Nothing connects
// with it. The init script already created the database, so Aspire's CREATE DATABASE finds it and skips.
var db = postgres.AddDatabase("ticketrush-db", databaseName);

// One connection string per role, built from the server's endpoint and that role's secret parameter.
// "ticketrush" is the name the Api already reads (builder.AddNpgsqlDataSource("ticketrush")).
var endpoint = postgres.Resource.PrimaryEndpoint;
var migratorConnection = builder.AddConnectionString("ticketrush-migrator", ReferenceExpression.Create(
    $"Host={endpoint.Property(EndpointProperty.Host)};Port={endpoint.Property(EndpointProperty.Port)};Database=ticketrush;Username=ticketrush_migrator;Password={migratorPassword}"));
var appConnection = builder.AddConnectionString("ticketrush", ReferenceExpression.Create(
    $"Host={endpoint.Property(EndpointProperty.Host)};Port={endpoint.Property(EndpointProperty.Port)};Database=ticketrush;Username=ticketrush_app;Password={appPassword}"));

var redis = builder.AddRedis("redis")
    .WithLifetime(ContainerLifetime.Persistent);

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithManagementPlugin()
    .WithLifetime(ContainerLifetime.Persistent);

var seq = builder.AddSeq("seq")
    .WithLifetime(ContainerLifetime.Persistent);

// Mailpit: a fake SMTP server that keeps every email and shows it in a web UI (the "http" endpoint in the dashboard).
// Nothing it receives ever leaves the machine, so confirmation and reset links can be clicked safely in development.
// Plain image (not a hosting package): two ports, no client library, nothing else to pull in.
var mailpit = builder.AddContainer("mailpit", "axllent/mailpit", "v1.34")
    .WithHttpEndpoint(targetPort: 8025, name: "http")
    .WithEndpoint(targetPort: 1025, name: "smtp")
    .WithLifetime(ContainerLifetime.Persistent);
var smtp = mailpit.GetEndpoint("smtp");

// The first admin, created by the migrator (Identity:BootstrapAdmin). The password is a secret parameter, generated on
// first run and kept in this project's user secrets: read it with `dotnet user-secrets list`, or set your own with
// `dotnet user-secrets set Parameters:identity-admin-password <value>` (at least 12 characters).
var adminEmail = builder.AddParameter("identity-admin-email", "admin@ticketrush.local");
var adminPassword = builder.AddParameter("identity-admin-password", StrongPassword(), secret: true, persist: true);

// The ES256 key that signs access tokens (Identity:Jwt:SigningKey): an EC P-256 private key in PEM. Generated on first
// run and kept in this project's user secrets (Parameters:identity-jwt-signing-key), so tokens survive restarts. Only
// the Api gets it; anything that only validates tokens needs the public half. To rotate: remove the user secret and
// restart (every signed-in user has to sign in again, until key rotation with JWKS exists).
var jwtSigningKey = builder.AddParameter("identity-jwt-signing-key", new EcP256PrivateKeyPemDefault(), secret: true, persist: true);

// The HMAC key for stored sign-in codes (Identity:Otp:Pepper): 32 random bytes, Base64. Generated on first run and kept
// in this project's user secrets (Parameters:identity-otp-pepper). Kept out of the database on purpose: a stolen
// otp_codes table is useless without it. Rotating it only invalidates codes issued in the last 5 minutes.
var otpPepper = builder.AddParameter("identity-otp-pepper", new RandomBase64Default(), secret: true, persist: true);

// Google sign-in (Identity:Google:ClientId / ClientSecret): the OAuth client from the Google Cloud console, with
// https://localhost:<api port>/signin-oidc as an authorized redirect URI. No defaults: on first run the dashboard asks
// for them and saves them in this project's user secrets, or set them yourself:
//   dotnet user-secrets set Parameters:google-client-id <id>
//   dotnet user-secrets set Parameters:google-client-secret <secret>
// Never in appsettings.json. The Api refuses to start without them.
var googleClientId = builder.AddParameter("google-client-id", secret: true);
var googleClientSecret = builder.AddParameter("google-client-secret", secret: true);

// Applies every module's migrations as ticketrush_migrator, bootstraps the first admin, then exits.
var migrator = builder.AddDotnetProject("migrator", "../TicketRush.MigrationService/TicketRush.MigrationService.csproj")
    .WithReference(migratorConnection)
    .WithEnvironment("Identity__BootstrapAdmin__Email", adminEmail)
    .WithEnvironment("Identity__BootstrapAdmin__Password", adminPassword)
    .WaitFor(db);

// The Api connects as ticketrush_app (no DDL), and starts only after the migrator exited with code 0.
builder.AddDotnetProject("api", "../../Api/TicketRush.Api/TicketRush.Api.csproj")
    .WithReference(appConnection)
    .WaitForCompletion(migrator)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithReference(seq).WaitFor(seq)
    // Account emails go to Mailpit, which speaks plain SMTP (EmailOptions defaults to STARTTLS everywhere else).
    .WithEnvironment("Email__SmtpHost", smtp.Property(EndpointProperty.Host))
    .WithEnvironment("Email__SmtpPort", smtp.Property(EndpointProperty.Port))
    .WithEnvironment("Email__Security", "None")
    .WithEnvironment("Identity__Jwt__SigningKey", jwtSigningKey)
    .WithEnvironment("Identity__Otp__Pepper", otpPepper)
    .WithEnvironment("Identity__Google__ClientId", googleClientId)
    .WithEnvironment("Identity__Google__ClientSecret", googleClientSecret)
    .WaitFor(mailpit);

builder.Build().Run();

static GenerateParameterDefault StrongPassword() => new() { MinLength = 32, Special = false };

/// <summary>Default value for the JWT signing key parameter: a fresh EC P-256 private key (PKCS#8 PEM).</summary>
internal sealed class EcP256PrivateKeyPemDefault : ParameterDefault
{
    public override string GetDefaultValue()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return key.ExportPkcs8PrivateKeyPem();
    }

    // Deployment manifests never carry a generated private key: the deploy target must supply it as a secret.
    public override void WriteToManifest(ManifestPublishingContext context)
    {
    }
}

/// <summary>Default value for a key parameter: 32 bytes from the OS's cryptographic RNG, Base64.</summary>
internal sealed class RandomBase64Default : ParameterDefault
{
    public override string GetDefaultValue() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    // Like the signing key: a deploy target supplies its own secret, the manifest never carries one.
    public override void WriteToManifest(ManifestPublishingContext context)
    {
    }
}
