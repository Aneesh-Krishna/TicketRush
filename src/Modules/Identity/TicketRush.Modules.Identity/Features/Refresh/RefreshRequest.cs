using FluentValidation;

using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Features.Refresh;

internal sealed record RefreshRequest(string RefreshToken);

internal sealed class RefreshRequestValidator : AbstractValidator<RefreshRequest>
{
    public RefreshRequestValidator()
    {
        // Shape only. A well-sized string that isn't one of our tokens is a 401, like any other unknown token.
        RuleFor(request => request.RefreshToken)
            .NotEmpty()
            .MaximumLength(RefreshTokenSecret.MaxEncodedLength);
    }
}
