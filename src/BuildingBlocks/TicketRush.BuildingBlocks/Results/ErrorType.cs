namespace TicketRush.BuildingBlocks.Results;

/// <summary>The kind of failure. Decides the HTTP status code in <see cref="ResultExtensions.ToProblem(Error)"/>.</summary>
public enum ErrorType
{
    /// <summary>The input breaks a business rule (400).</summary>
    Validation,

    /// <summary>The resource does not exist, or the caller may not know it exists (404).</summary>
    NotFound,

    /// <summary>The request clashes with the current state, e.g. a duplicate or a stale version (409).</summary>
    Conflict,

    /// <summary>The caller is not authenticated (401).</summary>
    Unauthorized,

    /// <summary>The caller is authenticated but not allowed to do this (403).</summary>
    Forbidden,

    /// <summary>The caller has made too many attempts; try again later (429).</summary>
    TooManyRequests,

    /// <summary>
    /// The caller's precondition does not hold: the <c>If-Match</c> ETag is not the current version, because someone
    /// changed the resource since the caller read it (412).
    /// </summary>
    PreconditionFailed,

    /// <summary>The request must be conditional (carry <c>If-Match</c>) and is not (428).</summary>
    PreconditionRequired,
}
