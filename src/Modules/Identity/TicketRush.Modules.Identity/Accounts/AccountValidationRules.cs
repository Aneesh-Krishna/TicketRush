using FluentValidation;

namespace TicketRush.Modules.Identity.Accounts;

/// <summary>
/// Boundary checks shared by the account slices: shape and size only. Password strength rules (minimum length,
/// unique characters) are Identity's password validators, configured in IdentityModule, and run in the handlers.
/// </summary>
internal static class AccountValidationRules
{
    public static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .MaximumLength(AccountRules.MaxEmailLength)
            .EmailAddress();

    public static IRuleBuilderOptions<T, string> ValidPasswordInput<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .MaximumLength(AccountRules.MaxPasswordLength);

    public static IRuleBuilderOptions<T, string> ValidToken<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .MaximumLength(AccountRules.MaxTokenLength);

    public static IRuleBuilderOptions<T, Guid> ValidUserId<T>(this IRuleBuilder<T, Guid> rule) =>
        rule.NotEmpty();
}
