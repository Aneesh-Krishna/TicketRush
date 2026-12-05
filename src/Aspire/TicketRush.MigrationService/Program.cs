using TicketRush.BuildingBlocks.Auditing;
using TicketRush.MigrationService;
using TicketRush.Modules.Catalog;
using TicketRush.Modules.Identity;

// Applies every module's EF Core migrations, runs the seeders, then exits. The AppHost starts the Api only after this
// exits with code 0 (WaitForCompletion), so the Api never runs DDL and never connects as a role that can.
var builder = Host.CreateApplicationBuilder(args);

// Telemetry only: this process serves no HTTP, so it skips AddServiceDefaults' health endpoints.
builder.ConfigureOpenTelemetry();
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource(MigrationWorker.ActivitySourceName));

// Role ticketrush_migrator: owns the module schemas, so it may create and alter tables in them.
builder.AddNpgsqlDataSource("ticketrush-migrator");

// Each call registers one DbContext and its IModuleDatabase. A new module adds one line here.
builder.Services.AddAuditLog();
builder.Services.AddIdentityDatabase();
builder.Services.AddCatalogDatabase();

// Seeders run after every migration. Identity: the first admin, from Identity:BootstrapAdmin (set by the AppHost).
builder.Services.AddIdentitySeeding();

builder.Services.AddHostedService<MigrationWorker>();

builder.Build().Run();
