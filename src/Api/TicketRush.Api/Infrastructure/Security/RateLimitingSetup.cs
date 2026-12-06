using System.Globalization;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

using TicketRush.BuildingBlocks.Http;

namespace TicketRush.Api.Infrastructure.Security;

internal static class RateLimitingSetup
{
    private const string UnknownClient = "unknown";

    /// <summary>
    /// Three layers, all partitioned by client IP (each IP has its own counter):
    /// <list type="bullet">
    /// <item>Global limiter: every request, generous. Stops one client from flooding the whole API.</item>
    /// <item><see cref="RateLimitPolicies.Auth"/>: strict, opted into by credential endpoints. Slows down password
    /// guessing and OTP brute force. A request to such an endpoint counts against both limits.</item>
    /// <item><see cref="RateLimitPolicies.Public"/>: opted into by anonymous read endpoints (event list, venues), which
    /// anyone can call without an account. Slows down scraping and expensive paging.</item>
    /// </list>
    /// Rejected requests get 429 with Retry-After; UseStatusCodePages adds the ProblemDetails body.
    /// QueueLimit 0: over the limit means rejected now, not parked in memory until a permit frees up.
    /// </summary>
    public static IServiceCollection AddTicketRushRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<RateLimitingOptions>()
            .BindConfiguration(RateLimitingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>()
            .Configure<IOptions<RateLimitingOptions>>((limiter, settings) =>
            {
                RateLimitingOptions limits = settings.Value;

                limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                limiter.OnRejected = AddRetryAfterHeader;

                limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        ClientIp(context),
                        _ => FixedWindow(limits.GlobalPermitLimit, limits.GlobalWindowSeconds)));

                limiter.AddPolicy(RateLimitPolicies.Auth, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        ClientIp(context),
                        _ => FixedWindow(limits.AuthPermitLimit, limits.AuthWindowSeconds)));

                limiter.AddPolicy(RateLimitPolicies.Public, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        ClientIp(context),
                        _ => FixedWindow(limits.PublicPermitLimit, limits.PublicWindowSeconds)));
            });

        return services;
    }

    /// <summary>
    /// The partition key: the IP the TCP connection came from.
    /// Phase 4: once Nginx is in front, every connection comes from Nginx, so all clients would share one
    /// partition (one user could lock everyone out of login). Before that, add UseForwardedHeaders() as the first
    /// middleware, trusting X-Forwarded-For only from Nginx (KnownProxies/KnownNetworks), so RemoteIpAddress is
    /// the real client again and a client can't pick its own partition by sending the header itself.
    /// IPv6 note: one client usually owns a whole /64, so per-address partitions are easy to rotate through;
    /// consider partitioning IPv6 by /64 when this moves to Redis (Phase 7).
    /// </summary>
    private static string ClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? UnknownClient;

    private static FixedWindowRateLimiterOptions FixedWindow(int permitLimit, int windowSeconds) => new()
    {
        PermitLimit = permitLimit,
        Window = TimeSpan.FromSeconds(windowSeconds),
        QueueLimit = 0,
    };

    private static ValueTask AddRetryAfterHeader(OnRejectedContext context, CancellationToken cancellationToken)
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        return ValueTask.CompletedTask;
    }
}
