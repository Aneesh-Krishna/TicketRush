using FluentValidation;

using TicketRush.Modules.Identity.Accounts;

namespace TicketRush.Modules.Identity.Features.Login;

internal sealed record LoginRequest(string Email, string Password);

internal sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(request => request.Email).ValidEmail();

        // Shape only. Strength rules apply when a password is set, not when it is checked: a password that met
        // older, weaker rules must still be able to sign in.
        RuleFor(request => request.Password).ValidPasswordInput();
    }
}
