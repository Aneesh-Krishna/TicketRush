using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

using Serilog.Context;

namespace TicketRush.BuildingBlocks.Correlation;

/// <summary>
/// Gives every request a correlation ID: the client's <c>X-Correlation-Id</c> if it is valid, otherwise a new one.
/// The ID is echoed on the response, pushed into the Serilog LogContext (so every log line written while the
/// request runs carries it) and tagged on the current Activity (so it shows on the trace).
/// Register it first in the pipeline, before request logging and the exception handler, so their log lines have it too.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string correlationId = Resolve(context.Request.Headers[CorrelationId.HeaderName]);

        context.SetCorrelationId(correlationId);
        Activity.Current?.SetTag(CorrelationId.ActivityTagName, correlationId);

        // OnStarting, not a header set now: the exception handler clears the response headers before it writes
        // its 500, and this callback still runs after that, so error responses carry the ID too.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[CorrelationId.HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty(CorrelationId.LogPropertyName, correlationId))
        {
            await next(context);
        }
    }

    // Exactly one header value that passes the rules; anything else (missing, repeated, invalid) gets a new ID.
    private static string Resolve(StringValues header) =>
        header.Count == 1 && CorrelationId.IsValid(header[0]) ? header[0]! : CorrelationId.NewId();
}

public static class CorrelationIdApplicationBuilderExtensions
{
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app) =>
        app.UseMiddleware<CorrelationIdMiddleware>();
}
