using System.Net;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Email;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.Otp;

namespace TicketRush.Modules.Identity.Features.RequestOtp;

/// <summary>
/// Emails a sign-in code to a confirmed account. The new code replaces the user's previous one (delete + insert in
/// one transaction), which also gives it a fresh attempt count; the per-email request limit is what stops a caller
/// from turning that into unlimited guesses. The caller gets 202 whatever happens here.
/// </summary>
internal sealed class RequestOtpHandler(
    IdentityDbContext db,
    AppUserManager users,
    ILookupNormalizer normalizer,
    OtpCodeHasher hasher,
    OtpEmailRateLimiter limiter,
    IEmailSender emailSender,
    AccountAudit audit,
    TimeProvider timeProvider)
{
    private const string Tag = "Identity.RequestOtp";

    public async Task HandleAsync(RequestOtpRequest request, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        // Counted before the account lookup, for every email, so the limit itself reveals nothing.
        if (!limiter.TryAcquireRequest(normalizer.NormalizeEmail(request.Email.Trim())))
        {
            await audit.WriteAsync(IdentityAuditActions.OtpRequested, AuditOutcome.Denied, actor: null, target: null, ipAddress, cancellationToken);
            return;
        }

        AppUser? user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || !await users.IsEmailConfirmedAsync(user))
        {
            await audit.WriteAsync(IdentityAuditActions.OtpRequested, AuditOutcome.Failure, actor: null, user?.Id, ipAddress, cancellationToken);
            return;
        }

        string code = OtpCodeHasher.NewCode();
        DateTimeOffset now = timeProvider.GetUtcNow();

        try
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // The old code (if any) stops existing: a superseded code can't match anything any more.
            await db.OtpCodes.TagWith(Tag).Where(otp => otp.UserId == user.Id).ExecuteDeleteAsync(cancellationToken);

            db.OtpCodes.Add(new OtpCode
            {
                Id = Guid.CreateVersion7(),
                UserId = user.Id,
                CodeHash = hasher.Hash(code),
                CreatedAt = now,
                ExpiresAt = now + OtpRules.Lifetime,
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A parallel request for the same user inserted its code first (unique user_id). Theirs stands; this
            // code was never stored, so it isn't sent.
            await audit.WriteAsync(IdentityAuditActions.OtpRequested, AuditOutcome.Failure, actor: null, user.Id, ipAddress, cancellationToken);
            return;
        }

        await emailSender.SendAsync(AccountEmails.SignInCode(user.Email!, code), cancellationToken);
        await audit.WriteAsync(IdentityAuditActions.OtpRequested, AuditOutcome.Success, actor: null, user.Id, ipAddress, cancellationToken);
    }
}
