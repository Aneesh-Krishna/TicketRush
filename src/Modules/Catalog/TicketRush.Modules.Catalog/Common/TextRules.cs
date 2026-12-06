using FluentValidation;

namespace TicketRush.Modules.Catalog.Common;

internal static class TextRules
{
    /// <summary>
    /// A required display text: not blank, at most <paramref name="maxLength"/> characters, no leading or trailing
    /// spaces (" Stalls" and "Stalls" would be two different sections that look the same), and no control characters
    /// (newlines and escapes in a name end up in emails, PDFs and logs). Rejected, never silently trimmed.
    /// </summary>
    public static IRuleBuilderOptions<T, string> ValidName<T>(this IRuleBuilder<T, string> rule, int maxLength) =>
        rule.NotEmpty()
            .MaximumLength(maxLength)
            .Must(value => value is null || value.Trim().Length == value.Length)
            .WithMessage("'{PropertyName}' must not start or end with whitespace.")
            .Must(value => value is null || !value.Any(char.IsControl))
            .WithMessage("'{PropertyName}' must not contain control characters.");

    /// <summary>Optional long text: may contain line breaks (a description), but no other control characters.</summary>
    public static IRuleBuilderOptions<T, string?> ValidOptionalText<T>(this IRuleBuilder<T, string?> rule, int maxLength) =>
        rule.MaximumLength(maxLength)
            .Must(value => value is null || !value.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            .WithMessage("'{PropertyName}' must not contain control characters other than line breaks and tabs.");
}
