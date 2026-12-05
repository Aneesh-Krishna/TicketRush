using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.ServiceDiscovery;

using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Microsoft.Extensions.Hosting;

// Adds common Aspire services: service discovery, resilience, health checks, and OpenTelemetry.
// This project should be referenced by each service project in your solution.
// To learn more about using this project, see https://aka.ms/aspire/service-defaults
public static class Extensions
{
    private const string HealthEndpointPath = "/health";
    private const string AlivenessEndpointPath = "/alive";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.ConfigureOpenTelemetry();

        builder.AddDefaultHealthChecks();

        builder.Services.AddServiceDiscovery();

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Turn on resilience by default
            http.AddStandardResilienceHandler();

            // Turn on service discovery by default
            http.AddServiceDiscovery();
        });

        // Uncomment the following to restrict the allowed schemes for service discovery.
        // builder.Services.Configure<ServiceDiscoveryOptions>(options =>
        // {
        //     options.AllowedSchemes = ["https"];
        // });

        return builder;
    }

    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        // Logs are NOT exported from here. The Api uses Serilog as its one logging pipeline and Serilog exports
        // them over OTLP itself (ADR 0004). Adding the OpenTelemetry logger provider as well would send every
        // log line twice. This SDK carries metrics and traces only.

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();
            })
            .WithTracing(tracing =>
            {
                tracing.AddSource(builder.Environment.ApplicationName)
                    .AddAspNetCoreInstrumentation(tracing =>
                        // Exclude health check requests from tracing
                        tracing.Filter = context =>
                            !context.Request.Path.StartsWithSegments(HealthEndpointPath)
                            && !context.Request.Path.StartsWithSegments(AlivenessEndpointPath)
                    )
                    // Uncomment the following line to enable gRPC instrumentation (requires the OpenTelemetry.Instrumentation.GrpcNetClient package)
                    //.AddGrpcClientInstrumentation()
                    .AddHttpClientInstrumentation();
            });

        builder.AddOpenTelemetryExporters();

        return builder;
    }

    private static TBuilder AddOpenTelemetryExporters<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var useOtlpExporter = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

        if (useOtlpExporter)
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }

        // Uncomment the following lines to enable the Azure Monitor exporter (requires the Azure.Monitor.OpenTelemetry.AspNetCore package)
        //if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
        //{
        //    builder.Services.AddOpenTelemetry()
        //       .UseAzureMonitor();
        //}

        return builder;
    }

    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddHealthChecks()
            // Add a default liveness check to ensure app is responsive
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

        bool isDevelopment = builder.Environment.IsDevelopment();

        builder.Services.AddOptions<HealthEndpointsOptions>()
            .BindConfiguration(HealthEndpointsOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(
                options => isDevelopment || options.ManagementPort is not null,
                $"{HealthEndpointsOptions.SectionName}:{nameof(HealthEndpointsOptions.ManagementPort)} is required outside Development.")
            .ValidateOnStart();

        return builder;
    }

    /// <summary>
    /// /alive = liveness: only the "self" check. If it fails, the orchestrator restarts the process.
    /// /health = readiness: every check, including Postgres (added by Aspire.Npgsql). If it fails, the load
    /// balancer stops sending traffic but the process is not restarted.
    /// Development: open on every port, so the Aspire dashboard and you can hit them.
    /// Everywhere else: answered only on <see cref="HealthEndpointsOptions.ManagementPort"/>, an internal port that
    /// the load balancer does not expose; any other port gets 404. Anonymous (probes have no token) and the body
    /// is only "Healthy"/"Degraded"/"Unhealthy", never which dependency failed. See ADR 0004.
    /// </summary>
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        HealthEndpointsOptions options = app.Services.GetRequiredService<IOptions<HealthEndpointsOptions>>().Value;

        // All health checks must pass for app to be considered ready to accept traffic after starting
        IEndpointConventionBuilder health = app.MapHealthChecks(HealthEndpointPath);

        // Only health checks tagged with the "live" tag must pass for app to be considered alive
        IEndpointConventionBuilder alive = app.MapHealthChecks(AlivenessEndpointPath, new HealthCheckOptions
        {
            Predicate = r => r.Tags.Contains("live")
        });

        foreach (IEndpointConventionBuilder probe in new[] { health, alive })
        {
            // Public: probes carry no token, and they're reachable only on the management port outside Development.
            // No rate limiting: a throttled probe looks like a dead instance, and the orchestrator would pull it.
            probe.AllowAnonymous().DisableHttpMetrics().DisableRateLimiting();

            if (!app.Environment.IsDevelopment())
            {
                probe.RequireLocalPort(options.ManagementPort!.Value);
            }
        }

        return app;
    }

    /// <summary>
    /// Only answers when the connection arrived on <paramref name="port"/>; otherwise 404, as if the endpoint did
    /// not exist. Checks the socket's local port, not the Host header: RequireHost("*:port") would trust a header
    /// the client controls, so anyone could reach the endpoint on the public port by sending "Host: x:port".
    /// </summary>
    public static TBuilder RequireLocalPort<TBuilder>(this TBuilder builder, int port) where TBuilder : IEndpointConventionBuilder
    {
        builder.Add(endpoint =>
        {
            RequestDelegate inner = endpoint.RequestDelegate
                ?? throw new InvalidOperationException($"Endpoint '{endpoint.DisplayName}' has no request delegate.");

            endpoint.RequestDelegate = context =>
            {
                if (context.Connection.LocalPort == port)
                {
                    return inner(context);
                }

                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            };
        });

        return builder;
    }
}
