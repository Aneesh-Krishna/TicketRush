using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace TicketRush.Api.Infrastructure;

/// <summary>
/// Last line of defence for exceptions nobody handled (bugs, infrastructure faults). Expected failures are
/// Results, not exceptions. Logs the full exception here, on the server, and sends the client a generic 500
/// ProblemDetails with the traceId (added in <see cref="ProblemDetailsSetup"/>) so support can find the log
/// line. The exception's message, type and stack trace never go in the response: they can leak SQL, file paths,
/// library versions or other users' data.
/// One exception is the client's fault, not ours: <see cref="BadHttpRequestException"/>, thrown while reading a
/// bad request (body over the size limit: 413; malformed or truncated body: 400). It keeps its own status code
/// and is logged at Information, not as an error.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public const string Title = "An unexpected error occurred.";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ProblemDetails problem;

        if (exception is BadHttpRequestException badRequest)
        {
            LogBadRequest(logger, badRequest.StatusCode, httpContext.Request.Method, httpContext.Request.Path, badRequest.Message);

            // No Title: the ProblemDetails service fills in the standard one for the status ("Payload Too Large").
            problem = new ProblemDetails { Status = badRequest.StatusCode };
        }
        else
        {
            LogUnhandledException(logger, exception, httpContext.Request.Method, httpContext.Request.Path);

            problem = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = Title,
            };
        }

        httpContext.Response.StatusCode = problem.Status.Value;

        // Exception is deliberately NOT passed on in the ProblemDetailsContext, so nothing downstream can add it.
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
        });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Rejected bad request {RequestMethod} {RequestPath} with {StatusCode}: {Reason}")]
    private static partial void LogBadRequest(ILogger logger, int statusCode, string requestMethod, string requestPath, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception while processing {RequestMethod} {RequestPath}")]
    private static partial void LogUnhandledException(ILogger logger, Exception exception, string requestMethod, string requestPath);
}
