using System.Text.RegularExpressions;

using Serilog.Core;
using Serilog.Events;

namespace TicketRush.BuildingBlocks.Logging;

/// <summary>
/// The PII masking policy for logs. Runs on every log event, after all other enrichers, and rewrites property
/// values before any sink sees them:
/// <list type="bullet">
/// <item>Secrets (any property whose name contains a word like password, token, otp, secret, apikey, authorization,
/// cookie or credential) are replaced with <see cref="RedactedValue"/>. Their values are never logged.</item>
/// <item>Email addresses are masked to <c>a***@example.com</c>, both in properties named like an email and in any
/// string value that looks like one.</item>
/// </list>
/// It walks nested objects, dictionaries and lists, so <c>{@Request}</c> (destructured) is covered too.
/// Why an enricher rather than an <c>IDestructuringPolicy</c>: Serilog only asks destructuring policies about
/// objects logged with <c>@</c>; a plain <c>{Email}</c> or <c>{Password}</c> string never reaches one.
/// Not covered: an object logged without <c>@</c> is captured with ToString() (a record prints all its members),
/// so never log request objects that hold secrets without <c>@</c>.
/// </summary>
public sealed partial class SensitiveDataMaskingEnricher : ILogEventEnricher
{
    public const string RedactedValue = "***REDACTED***";

    // Compared against the words of a property name: "AccessToken" -> access, token; "api_key" -> api, key.
    private static readonly HashSet<string> SecretWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "passwd", "pwd", "passphrase", "secret", "token", "otp", "apikey",
        "authorization", "cookie", "credential", "pin", "cvv", "cvc",
    };

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        // Copy first: the dictionary can't change while we enumerate it.
        foreach ((string name, LogEventPropertyValue value) in logEvent.Properties.ToArray())
        {
            LogEventPropertyValue masked = Mask(name, value);
            if (!ReferenceEquals(masked, value))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, masked));
            }
        }
    }

    /// <summary>Returns the same instance when nothing needed masking, so unchanged events cost no allocations.</summary>
    internal static LogEventPropertyValue Mask(string? name, LogEventPropertyValue value)
    {
        if (name is not null && IsSecretName(name))
        {
            return new ScalarValue(RedactedValue);
        }

        return value switch
        {
            ScalarValue { Value: string text } when IsEmailName(name) || LooksLikeEmail(text) => new ScalarValue(MaskEmail(text)),
            StructureValue structure => MaskStructure(structure),
            SequenceValue sequence => MaskSequence(name, sequence),
            DictionaryValue dictionary => MaskDictionary(dictionary),
            _ => value,
        };
    }

    /// <summary><c>alice@example.com</c> becomes <c>a***@example.com</c>. A value that is not an email is fully redacted.</summary>
    internal static string MaskEmail(string value)
    {
        int at = value.LastIndexOf('@');
        if (at <= 0 || at == value.Length - 1)
        {
            return RedactedValue;
        }

        return string.Concat(value.AsSpan(0, 1), "***", value.AsSpan(at));
    }

    internal static bool IsSecretName(string name)
    {
        string[] words = SplitWords(name);
        for (int i = 0; i < words.Length; i++)
        {
            string word = words[i];
            if (SecretWords.Contains(word) || SecretWords.Contains(word.TrimEnd('s', 'S')))
            {
                return true;
            }

            // "api" + "key" (ApiKey, api_key, X-Api-Key)
            if (i + 1 < words.Length && SecretWords.Contains(word + words[i + 1]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsEmailName(string? name) =>
        name is not null && SplitWords(name).Any(w => w.Equals("email", StringComparison.OrdinalIgnoreCase)
                                                   || w.Equals("emails", StringComparison.OrdinalIgnoreCase));

    private static bool LooksLikeEmail(string text) => text.Length <= 320 && EmailPattern().IsMatch(text);

    // "AccessToken" -> ["Access", "Token"]; "api_key" -> ["api", "key"]; "OTPCode" -> ["OTP", "Code"].
    private static string[] SplitWords(string name) =>
        WordPattern().Matches(name).Select(m => m.Value).ToArray();

    private static StructureValue MaskStructure(StructureValue structure)
    {
        LogEventProperty[]? changed = null;
        LogEventProperty[] properties = structure.Properties as LogEventProperty[] ?? structure.Properties.ToArray();

        for (int i = 0; i < properties.Length; i++)
        {
            LogEventPropertyValue masked = Mask(properties[i].Name, properties[i].Value);
            if (!ReferenceEquals(masked, properties[i].Value))
            {
                changed ??= (LogEventProperty[])properties.Clone();
                changed[i] = new LogEventProperty(properties[i].Name, masked);
            }
        }

        return changed is null ? structure : new StructureValue(changed, structure.TypeTag);
    }

    // Elements of a list keep the list's name, so Emails = ["a@x.com"] or Tokens = ["..."] are covered.
    private static SequenceValue MaskSequence(string? name, SequenceValue sequence)
    {
        LogEventPropertyValue[] elements = sequence.Elements.ToArray();
        bool any = false;
        for (int i = 0; i < elements.Length; i++)
        {
            LogEventPropertyValue masked = Mask(name, elements[i]);
            any |= !ReferenceEquals(masked, elements[i]);
            elements[i] = masked;
        }

        return any ? new SequenceValue(elements) : sequence;
    }

    private static DictionaryValue MaskDictionary(DictionaryValue dictionary)
    {
        bool any = false;
        List<KeyValuePair<ScalarValue, LogEventPropertyValue>> entries = [];
        foreach ((ScalarValue key, LogEventPropertyValue value) in dictionary.Elements)
        {
            LogEventPropertyValue masked = Mask(key.Value?.ToString(), value);
            any |= !ReferenceEquals(masked, value);
            entries.Add(new(key, masked));
        }

        return any ? new DictionaryValue(entries) : dictionary;
    }

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex WordPattern();
}
