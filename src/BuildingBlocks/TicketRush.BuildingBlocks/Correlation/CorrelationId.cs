using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Http;

namespace TicketRush.BuildingBlocks.Correlation;

/// <summary>
/// Rules for the correlation ID: the ID that ties together every log line, span and message caused by one
/// user action. A client may send its own (so it can quote it in a support ticket); we accept it only if it is
/// short and plain, because it ends up in logs, headers and traces.
/// </summary>
public static partial class CorrelationId
{
    public const string HeaderName = "X-Correlation-Id";

    /// <summary>Property name on every log event (Serilog LogContext).</summary>
    public const string LogPropertyName = "CorrelationId";

    /// <summary>Tag name on the request's Activity (trace span).</summary>
    public const string ActivityTagName = "correlation.id";

    public const int MaxLength = 64;

    private static readonly object ItemsKey = new();

    /// <summary>
    /// True when <paramref name="value"/> is 1-64 characters of <c>[A-Za-z0-9-]</c>. Anything else (CR/LF, spaces,
    /// quotes, very long values) could forge log lines or bloat every log event, so it is replaced, not cleaned up.
    /// </summary>
    public static bool IsValid(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= MaxLength && AllowedCharacters().IsMatch(value);

    /// <summary>A new ID: a GUID with hyphens (36 characters), which always passes <see cref="IsValid"/>.</summary>
    public static string NewId() => Guid.NewGuid().ToString("D");

    /// <summary>The correlation ID for this request, set by <see cref="CorrelationIdMiddleware"/>.</summary>
    public static string? GetCorrelationId(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.TryGetValue(ItemsKey, out object? value) ? value as string : null;
    }

    internal static void SetCorrelationId(this HttpContext context, string correlationId) =>
        context.Items[ItemsKey] = correlationId;

    // Anchored with \z (not $), so a trailing newline does not slip through.
    [GeneratedRegex(@"^[A-Za-z0-9-]+\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex AllowedCharacters();
}
