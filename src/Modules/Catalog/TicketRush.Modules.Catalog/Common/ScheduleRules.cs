using FluentValidation;

namespace TicketRush.Modules.Catalog.Common;

internal static class ScheduleRules
{
    /// <summary>
    /// An IANA time zone id this server knows, e.g. <c>Europe/London</c>. Windows ids ("GMT Standard Time") are
    /// refused even where the OS resolves them: clients and other services expect IANA ids.
    /// </summary>
    public static bool IsIanaTimeZone(string? id) =>
        !string.IsNullOrWhiteSpace(id)
        && id.Length <= CatalogRules.MaxTimeZoneLength
        && TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo? zone)
        && zone.HasIanaId;

    /// <summary>
    /// Start and end of an event: start in the future (and not absurdly far), end after start, and not longer than
    /// <see cref="CatalogRules.MaxEventDuration"/>. Any UTC offset is accepted; the handler stores UTC.
    /// </summary>
    public static void AddScheduleRules<T>(
        this AbstractValidator<T> validator, Func<T, DateTimeOffset> startsAt, Func<T, DateTimeOffset> endsAt, TimeProvider time)
    {
        validator.RuleFor(request => startsAt(request))
            .Must(start => start > time.GetUtcNow())
            .WithMessage("'Starts At' must be in the future.")
            .Must(start => start <= time.GetUtcNow() + CatalogRules.MaxScheduleAhead)
            .WithMessage("'Starts At' is too far in the future.")
            .OverridePropertyName("StartsAt");

        validator.RuleFor(request => endsAt(request))
            .Must((request, end) => end > startsAt(request))
            .WithMessage("'Ends At' must be after 'Starts At'.")
            .Must((request, end) => end - startsAt(request) <= CatalogRules.MaxEventDuration)
            .WithMessage($"An event lasts at most {CatalogRules.MaxEventDuration.TotalDays} days.")
            .OverridePropertyName("EndsAt");
    }
}
