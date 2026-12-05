using Microsoft.AspNetCore.Identity;

using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;

namespace TicketRush.Modules.Identity.Features.ConfirmEmail;

/// <summary>Marks the email confirmed if the token is valid for that user. Unknown user and bad token look the same.</summary>
internal sealed class ConfirmEmailHandler(AppUserManager users)
{
    public async Task<Result> HandleAsync(ConfirmEmailRequest request)
    {
        AppUser? user = await users.FindByIdAsync(request.UserId.ToString("D"));
        string? token = TokenEncoding.TryDecode(request.Token);
        if (user is null || token is null)
        {
            return AccountErrors.InvalidToken;
        }

        IdentityResult result = await users.ConfirmEmailAsync(user, token);
        return result.Succeeded ? Result.Success() : AccountErrors.InvalidToken;
    }
}
