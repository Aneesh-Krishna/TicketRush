using TicketRush.Modules.Catalog;
using TicketRush.Modules.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();                 // OpenTelemetry, health checks, resilience, service discovery
builder.AddNpgsqlDataSource("ticketrush");    // connection string injected by the AppHost
builder.AddSeqEndpoint("seq");                // also send logs and traces to Seq

builder.Services.AddOpenApi();

// The one clock for the app. Anything that expires (tokens, OTPs, holds) takes a TimeProvider,
// never DateTime.UtcNow, so tests can swap in a FakeTimeProvider and move time without sleeping.
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapDefaultEndpoints();                    // /health and /alive
app.MapIdentityModule();
app.MapCatalogModule();

app.Run();

// Makes the compiler-generated Program class visible to WebApplicationFactory<Program> in the integration tests.
public partial class Program;
