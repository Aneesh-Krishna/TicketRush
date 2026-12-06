using TicketRush.Api.Infrastructure;
using TicketRush.Api.Infrastructure.Security;
using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Correlation;
using TicketRush.BuildingBlocks.Email;
using TicketRush.BuildingBlocks.Markets;
using TicketRush.Modules.Catalog;
using TicketRush.Modules.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();                 // OpenTelemetry traces + metrics, health checks, resilience, service discovery
builder.AddNpgsqlDataSource("ticketrush");    // connection string injected by the AppHost: role ticketrush_app (data only, no DDL)
builder.AddSeqEndpoint("seq");                // traces to Seq (logs reach Seq through Serilog, see LoggingSetup)
builder.AddTicketRushLogging();               // Serilog: the one logging pipeline (ADR 0004)
builder.ConfigureTicketRushKestrel();         // no Server header, 1 MB request body limit

builder.Services.AddTicketRushProblemDetails(); // ProblemDetails for every error + GlobalExceptionHandler
builder.Services.AddTicketRushApiVersioning();  // /api/v{version}/<module>, plus one OpenAPI document per version (v1)

// Security baseline (Infrastructure/Security).
builder.Services.AddTicketRushAuthorization();  // fallback policy: every endpoint needs a signed-in user unless .AllowAnonymous()
builder.Services.AddTicketRushCors();           // one named policy from Cors:AllowedOrigins
builder.Services.AddTicketRushRateLimiting();   // global per-IP limit + strict "auth" policy
builder.Services.AddTicketRushHsts();
builder.Services.AddTicketRushAntiforgery();    // CSRF tokens for cookie-authenticated state changes (?mode=cookie)

// The one clock for the app. Anything that expires (tokens, OTPs, holds) takes a TimeProvider,
// never DateTime.UtcNow, so tests can swap in a FakeTimeProvider and move time without sleeping.
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddAuditLog();                  // IAuditLog: append-only audit.audit_log
builder.Services.AddEmail();                     // IEmailSender: SMTP via MailKit (Mailpit locally, from the AppHost)
builder.Services.AddMarkets(builder.Configuration); // markets (tenants): IMarketContext, per-market settings, feature flags (ADR-0011)
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);

var app = builder.Build();

// Order matters. Each middleware only sees what runs inside it. (Routing runs before all of these: the
// framework adds UseRouting() at the start when Program.cs doesn't call it, so CORS, the rate limiter and
// authorization below already know which endpoint matched and read its metadata.)
// Phase 4: app.UseForwardedHeaders() goes first, before anything reads the client IP or the scheme, once Nginx
// is in front. Without it the rate limiter sees Nginx's IP for every client and HSTS never sees HTTPS.
app.UseCorrelationId();              // 1. first, so every log line below carries the CorrelationId
app.UseSecurityHeaders();            // 2. nosniff, Referrer-Policy, CSP frame-ancestors on every response, errors too
app.UseTicketRushRequestLogging();   // 3. one summary line per request, with the final status (500 included)
app.UseExceptionHandler();           // 4. turns unhandled exceptions into a generic 500 ProblemDetails
app.UseStatusCodePages();            // 5. empty 4xx/5xx responses (401, 413, 429...) get a ProblemDetails body too
app.UseTicketRushHsts();             // 6. Strict-Transport-Security, outside Development only
app.UseHttpsRedirection();
app.UseCors(CorsSetup.PolicyName);   // 7. before auth, so a preflight (OPTIONS, never has a token) is answered here
app.UseAuthentication();             // 8. who is calling
app.UseRateLimiter();                // 9. after authentication (so limits can later be per user), before the 401/403
app.UseMarketResolution();           // 10. which market (X-Market or host), else 400. After the limiter, so a flood of bad
                                     //     markets is throttled; after authentication, which answers the OIDC callback
app.UseAuthorization();              // 11. may they call this endpoint (fallback policy or the endpoint's own)

app.MapTicketRushApiDocs();          // OpenAPI + Scalar, Development only
app.MapDefaultEndpoints();           // /health and /alive (ADR 0004)
app.MapIdentityModule();
app.MapCatalogModule();

app.Run();

// Makes the compiler-generated Program class visible to WebApplicationFactory<Program> in the integration tests.
public partial class Program;
