using FluentValidation;

using TicketRush.Modules.Identity.Accounts;

namespace TicketRush.Modules.Identity.Features.ConfirmEmail;

/// <param name="UserId">From the link's <c>userId</c>.</param>
/// <param name="Token">From the link's <c>token</c>, still Base64Url-encoded.</param>
internal sealed record ConfirmEmailRequest(Guid UserId, string Token);

internal sealed class ConfirmEmailRequestValidator : AbstractValidator<ConfirmEmailRequest>
{
    public ConfirmEmailRequestValidator()
    {
        RuleFor(request => request.UserId).ValidUserId();
        RuleFor(request => request.Token).ValidToken();
    }
}
