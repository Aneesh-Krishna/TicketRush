using System.Diagnostics;

using TicketRush.BuildingBlocks.Correlation;

namespace TicketRush.Api.Infrastructure;

internal static class ProblemDetailsSetup
{
    public const string TraceIdKey = "traceId";
    public const string CorrelationIdKey = "correlationId";

    /// <summary>
    /// One ProblemDetails shape for every error response (Result.ToProblem, validation, the 500 handler, empty
    /// 4xx from UseStatusCodePages): standard title/type for the status, plus traceId and correlationId so a
    /// caller can quote them and we can find the logs and the trace.
    /// </summary>
    public static IServiceCollection AddTicketRushProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            HttpContext http = context.HttpContext;

            context.ProblemDetails.Instance ??= $"{http.Request.Method} {http.Request.Path}";

            // The bare W3C trace id (32 hex chars), which is what the Aspire dashboard and Seq search by.
            // Overwrites the framework default, which is the full traceparent ("00-<trace>-<span>-01").
            context.ProblemDetails.Extensions[TraceIdKey] = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;

            if (http.GetCorrelationId() is { } correlationId)
            {
                context.ProblemDetails.Extensions[CorrelationIdKey] = correlationId;
            }
        });

        services.AddExceptionHandler<GlobalExceptionHandler>();

        return services;
    }
}
