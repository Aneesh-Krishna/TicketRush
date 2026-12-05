using FluentValidation;

using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.Logout;

internal sealed record LogoutRequest(string RefreshToken);

internal sealed class LogoutRequestValidator : AbstractValidator<LogoutRequest>
{
    public LogoutRequestValidator() =>
        RuleFor(request => request.RefreshToken)
            .NotEmpty()
            .MaximumLength(RefreshTokenSecret.MaxEncodedLength);
}
