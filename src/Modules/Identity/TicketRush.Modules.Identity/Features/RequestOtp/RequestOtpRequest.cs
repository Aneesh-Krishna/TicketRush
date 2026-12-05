using FluentValidation;

using TicketRush.Modules.Identity.Accounts;

namespace TicketRush.Modules.Identity.Features.RequestOtp;

internal sealed record RequestOtpRequest(string Email);

internal sealed class RequestOtpRequestValidator : AbstractValidator<RequestOtpRequest>
{
    public RequestOtpRequestValidator() => RuleFor(request => request.Email).ValidEmail();
}
