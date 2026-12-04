var builder = DistributedApplication.CreateBuilder(args);

// PostgreSQL 17 with pgvector. pg_stat_statements and auto_explain are preloaded so
// slow queries are visible from day one (see "Continuous query optimization" in the plan).
var postgres = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "pg17")
    .WithArgs(
        "-c", "shared_preload_libraries=pg_stat_statements,auto_explain",
        "-c", "pg_stat_statements.track=all",
        "-c", "auto_explain.log_min_duration=50ms",
        "-c", "auto_explain.log_analyze=on")
    .WithInitFiles("./postgres-init")
    .WithDataVolume("ticketrush-postgres-data")
    .WithLifetime(ContainerLifetime.Persistent);

var db = postgres.AddDatabase("ticketrush");

var redis = builder.AddRedis("redis")
    .WithLifetime(ContainerLifetime.Persistent);

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithManagementPlugin()
    .WithLifetime(ContainerLifetime.Persistent);

var seq = builder.AddSeq("seq")
    .WithLifetime(ContainerLifetime.Persistent);

builder.AddDotnetProject("api", "../../Api/TicketRush.Api/TicketRush.Api.csproj")
    .WithReference(db).WaitFor(db)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithReference(seq).WaitFor(seq);

builder.Build().Run();
