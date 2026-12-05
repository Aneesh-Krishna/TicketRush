using FluentValidation;

using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Otp;

namespace TicketRush.Modules.Identity.Features.VerifyOtp;

internal sealed record VerifyOtpRequest(string Email, string Code);

internal sealed class VerifyOtpRequestValidator : AbstractValidator<VerifyOtpRequest>
{
    public VerifyOtpRequestValidator()
    {
        RuleFor(request => request.Email).ValidEmail();

        // Exactly 6 ASCII digits. (char.IsAsciiDigit, not \d: \d also matches Arabic-Indic and other Unicode digits.)
        RuleFor(request => request.Code)
            .NotEmpty()
            .Length(OtpRules.CodeLength)
            .Must(code => code.All(char.IsAsciiDigit))
            .WithMessage($"The code must be {OtpRules.CodeLength} digits.");
    }
}
