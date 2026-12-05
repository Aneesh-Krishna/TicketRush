using FluentValidation;

using TicketRush.Modules.Identity.Accounts;

namespace TicketRush.Modules.Identity.Features.ChangePassword;

internal sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

internal sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(request => request.CurrentPassword).ValidPasswordInput();
        RuleFor(request => request.NewPassword).ValidPasswordInput();
    }
}
