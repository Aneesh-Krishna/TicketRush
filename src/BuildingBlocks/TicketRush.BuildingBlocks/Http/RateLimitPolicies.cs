namespace TicketRush.BuildingBlocks.Http;

/// <summary>
/// Names of the rate limiting policies the Api registers (RateLimitingSetup in TicketRush.Api). Modules use these
/// constants with <c>RequireRateLimiting(...)</c> instead of string literals, so a typo is a compile error rather
/// than a failure on the first request.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>
    /// Strict, per client IP: for endpoints an attacker would hammer to guess credentials or codes (login,
    /// register, refresh, OTP, password reset). On top of the global per-IP limit, which applies to every request.
    /// </summary>
    public const string Auth = "auth";

    /// <summary>
    /// Per client IP, for anonymous read endpoints (the public event list, venue pages). They need no account, so the
    /// only thing between a scraper and the database is this limit. On top of the global per-IP limit.
    /// </summary>
    public const string Public = "public";
}
