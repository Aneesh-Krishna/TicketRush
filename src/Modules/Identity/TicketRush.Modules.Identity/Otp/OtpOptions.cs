using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TicketRush.Modules.Identity.Otp;

/// <summary>
/// One-time sign-in code settings (section "Identity:Otp"). The code's own rules (6 digits, 5 minutes, 5 attempts)
/// are constants in <see cref="OtpRules"/>, not settings: they are the security design, not a deployment choice.
/// </summary>
internal sealed class OtpOptions
{
    public const string SectionName = "Identity:Otp";

    /// <summary>
    /// The HMAC key for stored codes: at least 32 random bytes, Base64. A secret (user-secrets or the AppHost's
    /// "identity-otp-pepper" parameter), never appsettings.json. Kept outside the database on purpose: someone who
    /// steals the otp_codes table without it can't test the 10^6 possible codes against the hashes.
    /// </summary>
    public string? Pepper { get; init; }

    /// <summary>Code requests per normalized email per window. Over it, the request still answers 202 but sends nothing.</summary>
    [Range(1, 100)]
    public int RequestsPerEmail { get; init; } = 3;

    /// <summary>Verify calls per normalized email per window, across all its codes. Over it: 429.</summary>
    [Range(1, 1000)]
    public int VerificationsPerEmail { get; init; } = 10;

    /// <summary>The per-email fixed window.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan EmailWindow { get; init; } = TimeSpan.FromMinutes(15);

    public const int MinPepperBytes = 32;

    /// <summary>The pepper's bytes, or null if it is missing, not Base64 or too short.</summary>
    internal static byte[]? DecodePepper(string? pepper)
    {
        if (string.IsNullOrWhiteSpace(pepper))
        {
            return null;
        }

        try
        {
            byte[] bytes = Convert.FromBase64String(pepper);
            return bytes.Length >= MinPepperBytes ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>Fails startup on a missing or weak pepper. The message never contains the value.</summary>
internal sealed class OtpOptionsValidator : IValidateOptions<OtpOptions>
{
    public ValidateOptionsResult Validate(string? name, OtpOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return OtpOptions.DecodePepper(options.Pepper) is null
            ? ValidateOptionsResult.Fail(
                $"{OtpOptions.SectionName}:{nameof(OtpOptions.Pepper)} is required: at least {OtpOptions.MinPepperBytes} random bytes, Base64-encoded (set it in user-secrets or the AppHost parameter).")
            : ValidateOptionsResult.Success;
    }
}

/// <summary>The fixed rules of a sign-in code.</summary>
internal static class OtpRules
{
    public const int CodeLength = 6;

    /// <summary>Codes are 000000 to 999999.</summary>
    public const int CodeSpace = 1_000_000;

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>Verification attempts per code, right or wrong. The next one fails even with the right code.</summary>
    public const int MaxAttempts = 5;
}
