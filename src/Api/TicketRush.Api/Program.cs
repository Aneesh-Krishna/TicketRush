using TicketRush.Api.Infrastructure;
using TicketRush.BuildingBlocks.Correlation;
using TicketRush.Modules.Catalog;
using TicketRush.Modules.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();                 // OpenTelemetry traces + metrics, health checks, resilience, service discovery
builder.AddNpgsqlDataSource("ticketrush");    // connection string injected by the AppHost
builder.AddSeqEndpoint("seq");                // traces to Seq (logs reach Seq through Serilog, see LoggingSetup)
builder.AddTicketRushLogging();               // Serilog: the one logging pipeline (ADR 0004)

builder.Services.AddTicketRushProblemDetails(); // ProblemDetails for every error + GlobalExceptionHandler
builder.Services.AddTicketRushApiVersioning();  // /api/v{version}/<module>, plus one OpenAPI document per version (v1)

// The one clock for the app. Anything that expires (tokens, OTPs, holds) takes a TimeProvider,
// never DateTime.UtcNow, so tests can swap in a FakeTimeProvider and move time without sleeping.
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);

var app = builder.Build();

// Order matters. Each middleware only sees what runs inside it:
app.UseCorrelationId();              // 1. first, so every log line below carries the CorrelationId
app.UseTicketRushRequestLogging();   // 2. one summary line per request, with the final status (500 included)
app.UseExceptionHandler();           // 3. turns unhandled exceptions into a generic 500 ProblemDetails
app.UseStatusCodePages();            // 4. empty 4xx/5xx responses get a ProblemDetails body too
app.UseHttpsRedirection();

app.MapTicketRushApiDocs();          // OpenAPI + Scalar, Development only
app.MapDefaultEndpoints();           // /health and /alive (ADR 0004)
app.MapIdentityModule();
app.MapCatalogModule();

app.Run();

// Makes the compiler-generated Program class visible to WebApplicationFactory<Program> in the integration tests.
public partial class Program;
