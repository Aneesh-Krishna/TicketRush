using FluentValidation;

using TicketRush.Modules.Identity.Accounts;

namespace TicketRush.Modules.Identity.Features.Register;

internal sealed record RegisterRequest(string Email, string Password);

internal sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(request => request.Email).ValidEmail();
        RuleFor(request => request.Password).ValidPasswordInput();
    }
}
