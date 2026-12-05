using System.Net;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Email;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;

namespace TicketRush.Modules.Identity.Features.ForgotPassword;

/// <summary>
/// Emails a single-use reset link if the email belongs to a confirmed account. The caller gets 202 either way.
/// Unconfirmed accounts get nothing: their owner hasn't proven the address yet, and the confirmation flow is theirs.
/// </summary>
internal sealed class ForgotPasswordHandler(AppUserManager users, AccountEmails emails, IEmailSender emailSender, AccountAudit audit)
{
    public async Task HandleAsync(ForgotPasswordRequest request, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        AppUser? user = await users.FindByEmailAsync(request.Email);
        if (user is null || !await users.IsEmailConfirmedAsync(user))
        {
            await audit.WriteAsync(IdentityAuditActions.PasswordResetRequested, AuditOutcome.Failure, actor: null, user?.Id, ipAddress, cancellationToken);
            return;
        }

        string token = await users.GeneratePasswordResetTokenAsync(user);
        await emailSender.SendAsync(emails.ResetPassword(user.Email!, user.Id, TokenEncoding.Encode(token)), cancellationToken);
        await audit.WriteAsync(IdentityAuditActions.PasswordResetRequested, AuditOutcome.Success, actor: null, user.Id, ipAddress, cancellationToken);
    }
}
