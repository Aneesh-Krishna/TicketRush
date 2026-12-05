using FluentValidation;

using TicketRush.Modules.Identity.Accounts;

namespace TicketRush.Modules.Identity.Features.ForgotPassword;

internal sealed record ForgotPasswordRequest(string Email);

internal sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator() => RuleFor(request => request.Email).ValidEmail();
}
