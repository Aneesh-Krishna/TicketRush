using TicketRush.BuildingBlocks.Email;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;

namespace TicketRush.Modules.Identity.Features.ResendConfirmation;

/// <summary>
/// Sends a fresh confirmation link if the email has an account that isn't confirmed yet. Otherwise does nothing.
/// The caller gets 202 either way.
/// </summary>
internal sealed class ResendConfirmationHandler(AppUserManager users, AccountEmails emails, IEmailSender emailSender)
{
    public async Task HandleAsync(ResendConfirmationRequest request, CancellationToken cancellationToken)
    {
        AppUser? user = await users.FindByEmailAsync(request.Email);
        if (user is null || user.EmailConfirmed)
        {
            return;
        }

        string token = await users.GenerateEmailConfirmationTokenAsync(user);
        await emailSender.SendAsync(emails.ConfirmEmail(user.Email!, user.Id, TokenEncoding.Encode(token)), cancellationToken);
    }
}
