using Microsoft.AspNetCore.Http.Features;

using OpenTelemetry;

using Serilog;
using Serilog.Events;
using Serilog.Sinks.OpenTelemetry;

using TicketRush.BuildingBlocks.Logging;

namespace TicketRush.Api.Infrastructure;

/// <summary>
/// Serilog is the only logging pipeline (ADR 0004). It replaces the Microsoft ILoggerFactory, so every
/// ILogger&lt;T&gt; call goes through Serilog and nothing else; the ServiceDefaults no longer register the
/// OpenTelemetry logger provider. If both exported, every log line would reach the dashboard twice.
/// Traces and metrics still go through the OpenTelemetry SDK (ServiceDefaults); Serilog stamps each log line
/// with the current trace and span id, so logs and traces stay linked.
/// </summary>
internal static class LoggingSetup
{
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string ServiceNameKey = "OTEL_SERVICE_NAME";
    private const string HealthPathPrefix = "/health";
    private const string AlivePathPrefix = "/alive";

    public static WebApplicationBuilder AddTicketRushLogging(this WebApplicationBuilder builder)
    {
        IConfiguration configuration = builder.Configuration;
        string serviceName = configuration[ServiceNameKey] ?? builder.Environment.ApplicationName;

        // preserveStaticLogger: we only log through DI's ILogger<T>. Not touching the static Log.Logger keeps
        // parallel test hosts in one process from overwriting each other's logger.
        builder.Services.AddSerilog(
            (services, logger) =>
            {
                logger
                    .ReadFrom.Configuration(configuration)  // levels and overrides from the "Serilog" section
                    .ReadFrom.Services(services)            // sinks/enrichers registered in DI (tests add an in-memory sink here)
                    .Enrich.FromLogContext()                 // CorrelationId and anything else pushed per request
                    .WriteTo.Console(formatProvider: System.Globalization.CultureInfo.InvariantCulture);

                // Aspire dashboard (or any OTLP collector). Endpoint, protocol, API-key header and resource
                // attributes all come from the OTEL_* variables Aspire injects. Not configured = no export,
                // rather than the sink's default of localhost:4317.
                if (!string.IsNullOrWhiteSpace(configuration[OtlpEndpointKey]))
                {
                    logger.WriteTo.OpenTelemetry(
                        options => options.OnBeginSuppressInstrumentation = SuppressInstrumentationScope.Begin,
                        key => configuration[key]);
                }

                // Seq, over its OTLP endpoint. The Aspire.Seq integration only wires the OpenTelemetry SDK,
                // which now carries traces only, so Serilog sends the logs.
                if (configuration.GetConnectionString("seq") is { Length: > 0 } seqUrl)
                {
                    logger.WriteTo.OpenTelemetry(
                        options =>
                        {
                            options.Endpoint = $"{seqUrl.TrimEnd('/')}/ingest/otlp/v1/logs";
                            options.Protocol = OtlpProtocol.HttpProtobuf;
                            options.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = serviceName };
                            options.OnBeginSuppressInstrumentation = SuppressInstrumentationScope.Begin;
                        },
                        ignoreEnvironment: true); // don't let OTEL_* redirect this sink to the dashboard
                }

                // Last, so it sees every property, including those added by the enrichers above.
                logger.Enrich.With<SensitiveDataMaskingEnricher>();
            },
            preserveStaticLogger: true,
            writeToProviders: false);

        return builder;
    }

    /// <summary>
    /// One summary line per request ("HTTP GET /api/v1/catalog/ping responded 200 in 3.2 ms") instead of
    /// ASP.NET Core's several. Register it after the correlation middleware, so the line carries the ID.
    /// </summary>
    public static IApplicationBuilder UseTicketRushRequestLogging(this IApplicationBuilder app) =>
        app.UseSerilogRequestLogging(options =>
        {
            // The DI logger built in AddTicketRushLogging. Without this the middleware uses the static Log.Logger,
            // which we deliberately leave unconfigured, and the request lines would go nowhere.
            options.Logger = app.ApplicationServices.GetRequiredService<Serilog.ILogger>();

            options.GetLevel = (context, _, exception) =>
                exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError
                    ? LogEventLevel.Error
                    : IsProbe(context.Request.Path)
                        ? LogEventLevel.Verbose // probes hit every few seconds; keep them out of the logs
                        : LogEventLevel.Information;

            options.EnrichDiagnosticContext = (diagnostics, context) =>
            {
                // The route template, not the raw path: low cardinality, and no ids or emails from the URL.
                if (context.Features.Get<IEndpointFeature>()?.Endpoint is RouteEndpoint endpoint)
                {
                    diagnostics.Set("RouteTemplate", endpoint.RoutePattern.RawText);
                }
            };
        });

    private static bool IsProbe(PathString path) =>
        path.StartsWithSegments(HealthPathPrefix) || path.StartsWithSegments(AlivePathPrefix);
}
