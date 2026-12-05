using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace TicketRush.Modules.Identity.Tokens;

/// <summary>
/// Access and refresh token settings (section "Identity:Jwt"). Validated when the host starts: a missing or broken
/// signing key stops the deploy instead of failing the first login.
/// </summary>
internal sealed class JwtOptions
{
    public const string SectionName = "Identity:Jwt";

    /// <summary>The <c>iss</c> claim: who issued the token. Every validator checks it.</summary>
    [Required]
    public string? Issuer { get; init; }

    /// <summary>The <c>aud</c> claim: who the token is for. A token minted for another API is refused here.</summary>
    [Required]
    public string? Audience { get; init; }

    /// <summary>
    /// The ES256 signing key: an EC private key on the P-256 curve, PEM-encoded ("-----BEGIN PRIVATE KEY-----" or
    /// "-----BEGIN EC PRIVATE KEY-----"). A secret: user-secrets or the AppHost's "identity-jwt-signing-key"
    /// parameter, never appsettings.json.
    /// </summary>
    public string? SigningKey { get; init; }

    /// <summary>
    /// Short on purpose: a JWT can't be revoked before it expires, so its lifetime is how long a stolen one works.
    /// </summary>
    [Range(typeof(TimeSpan), "00:01:00", "01:00:00")]
    public TimeSpan AccessTokenLifetime { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>How long a refresh token works if it is not used. Each rotation issues a fresh one.</summary>
    [Range(typeof(TimeSpan), "01:00:00", "90.00:00:00")]
    public TimeSpan RefreshTokenLifetime { get; init; } = TimeSpan.FromDays(14);
}

/// <summary>
/// Checks the signing key can actually sign ES256: parses as PEM, is a private key, on P-256. Error messages never
/// contain the key itself.
/// </summary>
internal sealed class JwtOptionsValidator : IValidateOptions<JwtOptions>
{
    private const string Key = $"{JwtOptions.SectionName}:{nameof(JwtOptions.SigningKey)}";

    public ValidateOptionsResult Validate(string? name, JwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.SigningKey))
        {
            return ValidateOptionsResult.Fail($"{Key} is required: a PEM-encoded EC P-256 private key (set it in user-secrets or the AppHost parameter).");
        }

        string? problem = JwtSigningKeys.DescribeProblem(options.SigningKey);
        return problem is null ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail($"{Key} {problem}");
    }
}
