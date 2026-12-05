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

// Applies every module's migrations as ticketrush_migrator, then exits.
var migrator = builder.AddDotnetProject("migrator", "../TicketRush.MigrationService/TicketRush.MigrationService.csproj")
    .WithReference(migratorConnection)
    .WaitFor(db);

// The Api connects as ticketrush_app (no DDL), and starts only after the migrator exited with code 0.
builder.AddDotnetProject("api", "../../Api/TicketRush.Api/TicketRush.Api.csproj")
    .WithReference(appConnection)
    .WaitForCompletion(migrator)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithReference(seq).WaitFor(seq);

builder.Build().Run();

static GenerateParameterDefault StrongPassword() => new() { MinLength = 32, Special = false };
