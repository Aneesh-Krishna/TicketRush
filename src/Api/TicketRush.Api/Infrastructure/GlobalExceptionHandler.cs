using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace TicketRush.Api.Infrastructure;

/// <summary>
/// Last line of defence for exceptions nobody handled (bugs, infrastructure faults). Expected failures are
/// Results, not exceptions. Logs the full exception here, on the server, and sends the client a generic 500
/// ProblemDetails with the traceId (added in <see cref="ProblemDetailsSetup"/>) so support can find the log
/// line. The exception's message, type and stack trace never go in the response: they can leak SQL, file paths,
/// library versions or other users' data.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public const string Title = "An unexpected error occurred.";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        LogUnhandledException(logger, exception, httpContext.Request.Method, httpContext.Request.Path);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;

        // Exception is deliberately NOT passed on in the ProblemDetailsContext, so nothing downstream can add it.
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = Title,
            },
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception while processing {RequestMethod} {RequestPath}")]
    private static partial void LogUnhandledException(ILogger logger, Exception exception, string requestMethod, string requestPath);
}
