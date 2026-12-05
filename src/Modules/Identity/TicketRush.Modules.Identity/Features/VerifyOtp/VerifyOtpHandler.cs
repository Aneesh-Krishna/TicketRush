using System.Net;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.Otp;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.VerifyOtp;

/// <summary>
/// Signs in with an emailed code. Every failure is the same <see cref="AccountErrors.InvalidOtp"/> 401, except the
/// per-email verify limit (429). Success starts a session exactly like a password login.
/// <para>
/// <b>Safe under parallel requests.</b> Reading the row and then checking <c>attempts &lt; 5</c> in C# would let 50
/// parallel guesses all read "0 attempts" and all be checked. So the rules live in the WHERE clauses of two UPDATEs,
/// and Postgres's row lock makes them take turns:
/// <list type="number">
/// <item>Spend an attempt: <c>UPDATE ... SET attempts = attempts + 1 WHERE id = @id AND consumed_at IS NULL AND
/// expires_at &gt; @now AND attempts &lt; 5</c>. No row updated: out of attempts, expired, used, or replaced by a
/// newer code (the id is gone). Only 5 requests can ever win this, however many race.</item>
/// <item>Compare the code with the stored HMAC in constant time.</item>
/// <item>Use the code: <c>UPDATE ... SET consumed_at = @now WHERE id = @id AND consumed_at IS NULL</c>. If two
/// requests with the right code race, exactly one updates the row; the other gets 401.</item>
/// </list>
/// </para>
/// </summary>
internal sealed class VerifyOtpHandler(
    IdentityDbContext db,
    AppUserManager users,
    ILookupNormalizer normalizer,
    OtpCodeHasher hasher,
    OtpEmailRateLimiter limiter,
    SessionTokens sessions,
    AccountAudit audit,
    TimeProvider timeProvider)
{
    private const string Tag = "Identity.VerifyOtp";

    public async Task<Result<AuthTokensResponse>> HandleAsync(VerifyOtpRequest request, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        string email = request.Email.Trim();
        if (!limiter.TryAcquireVerification(normalizer.NormalizeEmail(email)))
        {
            await audit.WriteAsync(IdentityAuditActions.OtpLogin, AuditOutcome.Denied, actor: null, target: null, ipAddress, cancellationToken);
            return AccountErrors.OtpRateLimited;
        }

        AppUser? user = await users.FindByEmailAsync(email);
        if (user is null || !await users.IsEmailConfirmedAsync(user))
        {
            await audit.WriteAsync(IdentityAuditActions.OtpLogin, AuditOutcome.Failure, actor: null, user?.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidOtp;
        }

        // A locked account (too many wrong passwords) can't get in through the side door either.
        if (await users.IsLockedOutAsync(user))
        {
            await audit.WriteAsync(IdentityAuditActions.OtpLogin, AuditOutcome.Denied, actor: null, user.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidOtp;
        }

        OtpCode? otp = await db.OtpCodes.TagWith(Tag).AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.UserId == user.Id, cancellationToken);
        if (otp is null)
        {
            await audit.WriteAsync(IdentityAuditActions.OtpLogin, AuditOutcome.Failure, actor: null, user.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidOtp;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        int reserved = await db.OtpCodes.TagWith(Tag)
            .Where(candidate => candidate.Id == otp.Id
                && candidate.ConsumedAt == null
                && candidate.ExpiresAt > now
                && candidate.Attempts < OtpRules.MaxAttempts)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.Attempts, candidate => candidate.Attempts + 1), cancellationToken);
        if (reserved == 0)
        {
            // Out of attempts is a brute-force signal (Denied); expired, used or replaced is ordinary (Failure).
            AuditOutcome outcome = otp.Attempts >= OtpRules.MaxAttempts ? AuditOutcome.Denied : AuditOutcome.Failure;
            await audit.WriteAsync(IdentityAuditActions.OtpLogin, outcome, actor: null, user.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidOtp;
        }

        if (!hasher.Matches(request.Code, otp.CodeHash))
        {
            await audit.WriteAsync(IdentityAuditActions.OtpLogin, AuditOutcome.Failure, actor: null, user.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidOtp;
        }

        int consumed = await db.OtpCodes.TagWith(Tag)
            .Where(candidate => candidate.Id == otp.Id && candidate.ConsumedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.ConsumedAt, now), cancellationToken);
        if (consumed == 0)
        {
            // Another request with the same code got there first: single use means only one of them signs in.
            await audit.WriteAsync(IdentityAuditActions.OtpLogin, AuditOutcome.Failure, actor: null, user.Id, ipAddress, cancellationToken);
            return AccountErrors.InvalidOtp;
        }

        AuthTokensResponse tokens = await sessions.StartSessionAsync(user, cancellationToken);
        await audit.WriteAsync(IdentityAuditActions.OtpLogin, AuditOutcome.Success, actor: user.Id, user.Id, ipAddress, cancellationToken);
        return tokens;
    }
}
