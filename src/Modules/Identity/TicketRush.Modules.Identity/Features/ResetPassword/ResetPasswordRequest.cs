using FluentValidation;

using TicketRush.Modules.Identity.Accounts;

namespace TicketRush.Modules.Identity.Features.ResetPassword;

/// <param name="UserId">From the link's <c>userId</c>.</param>
/// <param name="Token">From the link's <c>token</c>, still Base64Url-encoded.</param>
/// <param name="NewPassword">Must meet the password rules.</param>
internal sealed record ResetPasswordRequest(Guid UserId, string Token, string NewPassword);

internal sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(request => request.UserId).ValidUserId();
        RuleFor(request => request.Token).ValidToken();
        RuleFor(request => request.NewPassword).ValidPasswordInput();
    }
}
