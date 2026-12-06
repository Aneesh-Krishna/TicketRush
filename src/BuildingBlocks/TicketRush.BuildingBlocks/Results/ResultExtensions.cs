using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace TicketRush.BuildingBlocks.Results;

public static class ResultExtensions
{
    /// <summary>The ProblemDetails extension that carries <see cref="Error.Code"/>.</summary>
    public const string ErrorCodeKey = "code";

    /// <summary>
    /// Turns a failed result into a ProblemDetails response. Calling it on a success is a bug
    /// (the endpoint should have returned the value), so it throws.
    /// </summary>
    public static ProblemHttpResult ToProblem(this Result result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.IsSuccess)
        {
            throw new InvalidOperationException("A successful result cannot be turned into a problem.");
        }

        return result.Error.ToProblem();
    }

    /// <summary>
    /// Maps <see cref="Error.Type"/> to a status code. Title and type come from the standard defaults for that
    /// status; the message goes in <c>detail</c> and the code in the <c>code</c> extension. traceId and
    /// correlationId are added for every ProblemDetails response by the Api's AddProblemDetails customization.
    /// </summary>
    public static ProblemHttpResult ToProblem(this Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        return TypedResults.Problem(
            statusCode: StatusCodeFor(error.Type),
            detail: error.Message,
            type: TypeFor(error.Type),
            extensions: new Dictionary<string, object?> { [ErrorCodeKey] = error.Code });
    }

    // The framework's defaults cover the RFC 9110 statuses; 428 and 429 are defined in RFC 6585 and get no default link.
    private static string? TypeFor(ErrorType type) => type switch
    {
        ErrorType.TooManyRequests => "https://tools.ietf.org/html/rfc6585#section-4",
        ErrorType.PreconditionRequired => "https://tools.ietf.org/html/rfc6585#section-3",
        _ => null,
    };

    public static int StatusCodeFor(ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.TooManyRequests => StatusCodes.Status429TooManyRequests,
        ErrorType.PreconditionFailed => StatusCodes.Status412PreconditionFailed,
        ErrorType.PreconditionRequired => StatusCodes.Status428PreconditionRequired,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown error type."),
    };
}
