namespace TicketRush.BuildingBlocks.Results;

/// <summary>
/// An expected failure (a business outcome, not a bug). <see cref="Code"/> is stable and machine-readable,
/// e.g. <c>catalog.event_not_found</c>; <see cref="Message"/> is safe to show to the caller.
/// Never put internal details (SQL, stack traces, other users' data) in either.
/// </summary>
public sealed record Error(string Code, string Message, ErrorType Type)
{
    public static Error Validation(string code, string message) => new(code, message, ErrorType.Validation);

    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);

    public static Error Unauthorized(string code, string message) => new(code, message, ErrorType.Unauthorized);

    public static Error Forbidden(string code, string message) => new(code, message, ErrorType.Forbidden);

    public static Error TooManyRequests(string code, string message) => new(code, message, ErrorType.TooManyRequests);

    public static Error PreconditionFailed(string code, string message) => new(code, message, ErrorType.PreconditionFailed);

    public static Error PreconditionRequired(string code, string message) => new(code, message, ErrorType.PreconditionRequired);
}
