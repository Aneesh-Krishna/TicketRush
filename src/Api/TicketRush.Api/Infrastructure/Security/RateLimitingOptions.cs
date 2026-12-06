using System.ComponentModel.DataAnnotations;

namespace TicketRush.Api.Infrastructure.Security;

/// <summary>
/// Fixed-window limits per client IP (section "RateLimiting"). The defaults are the production values; override
/// per environment, e.g. <c>RateLimiting__AuthPermitLimit=10</c>.
/// These counters live in this process's memory. With 3 instances behind Nginx (Phase 4) a client effectively
/// gets 3x each limit; the distributed per-user limits backed by Redis come in Phase 7.
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Requests per window per IP, for every request.</summary>
    [Range(1, 100_000)]
    public int GlobalPermitLimit { get; init; } = 100;

    [Range(1, 3600)]
    public int GlobalWindowSeconds { get; init; } = 60;

    /// <summary>Requests per window per IP to endpoints with the <c>auth</c> policy (login, OTP, ...).</summary>
    [Range(1, 1000)]
    public int AuthPermitLimit { get; init; } = 5;

    [Range(1, 3600)]
    public int AuthWindowSeconds { get; init; } = 60;

    /// <summary>Requests per window per IP to anonymous read endpoints with the <c>public</c> policy (event list, venues).</summary>
    [Range(1, 10_000)]
    public int PublicPermitLimit { get; init; } = 60;

    [Range(1, 3600)]
    public int PublicWindowSeconds { get; init; } = 60;
}
