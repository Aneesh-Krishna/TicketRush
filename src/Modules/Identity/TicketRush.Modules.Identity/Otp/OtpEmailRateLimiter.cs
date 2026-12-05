using System.Threading.RateLimiting;

using Microsoft.Extensions.Options;

namespace TicketRush.Modules.Identity.Otp;

/// <summary>
/// The per-account half of OTP rate limiting, keyed by the normalized email (Identity's normalizer, so
/// "Ada@Example.com" and " ada@example.com" share one counter). The per-IP half is the "auth" policy on the
/// Identity route group. Both are needed: per-IP alone lets a botnet spread guesses for one account over thousands
/// of addresses; per-email alone lets one client probe thousands of accounts.
/// <para>
/// It counts every email, with or without an account, so its answers don't reveal which emails have accounts. It
/// can't run as rate-limiting middleware: the email is in the body, which middleware hasn't read yet.
/// In-process memory, like the IP limiter: with several instances each keeps its own counts (Redis in Phase 7).
/// </para>
/// </summary>
internal sealed class OtpEmailRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _requests;
    private readonly PartitionedRateLimiter<string> _verifications;

    public OtpEmailRateLimiter(IOptions<OtpOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        OtpOptions otp = options.Value;

        _requests = Create(otp.RequestsPerEmail, otp.EmailWindow);
        _verifications = Create(otp.VerificationsPerEmail, otp.EmailWindow);
    }

    public bool TryAcquireRequest(string normalizedEmail) => TryAcquire(_requests, normalizedEmail);

    public bool TryAcquireVerification(string normalizedEmail) => TryAcquire(_verifications, normalizedEmail);

    public void Dispose()
    {
        _requests.Dispose();
        _verifications.Dispose();
    }

    private static bool TryAcquire(PartitionedRateLimiter<string> limiter, string normalizedEmail)
    {
        using RateLimitLease lease = limiter.AttemptAcquire(normalizedEmail);
        return lease.IsAcquired;
    }

    // Idle partitions are dropped by the limiter itself, so memory doesn't grow with every email ever seen.
    private static PartitionedRateLimiter<string> Create(int permitLimit, TimeSpan window) =>
        PartitionedRateLimiter.Create<string, string>(email =>
            RateLimitPartition.GetFixedWindowLimiter(email, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = window,
                QueueLimit = 0,
            }));
}
