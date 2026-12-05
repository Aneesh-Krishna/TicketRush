using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Identity.Tokens;

/// <summary>
/// Mints access tokens: ES256-signed JWTs that live <see cref="JwtOptions.AccessTokenLifetime"/> (10 minutes).
/// Claims are the minimum an API needs to authorize a call: who (<c>sub</c>), which token (<c>jti</c>), what they
/// may do (<c>role</c>) and <c>email_verified</c>. No email, no name: a JWT is only signed, not encrypted, so anyone
/// holding it (browser, logs, proxies) can read every claim.
/// </summary>
internal sealed class AccessTokenIssuer(JwtSigningKeys keys, IOptions<JwtOptions> options, TimeProvider timeProvider)
{
    private static readonly JsonWebTokenHandler Handler = new()
    {
        // Times come from the app's TimeProvider below; the handler would otherwise fill in gaps with DateTime.UtcNow.
        SetDefaultTimesOnTokenCreation = false,
    };

    public AccessToken Issue(Guid userId, IReadOnlyCollection<string> roles, bool emailVerified)
    {
        ArgumentNullException.ThrowIfNull(roles);

        JwtOptions jwt = options.Value;
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        DateTime expires = now + jwt.AccessTokenLifetime;

        string token = Handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = keys.SigningCredentials,
            Claims = new Dictionary<string, object>
            {
                [AppClaims.Subject] = userId.ToString("D"),
                [AppClaims.TokenId] = Guid.NewGuid().ToString("N"),

                // Always an array, even for one role, so every consumer parses it the same way.
                [AppClaims.Role] = roles.ToArray(),
                [AppClaims.EmailVerified] = emailVerified,
            },
        });

        return new AccessToken(token, new DateTimeOffset(expires, TimeSpan.Zero));
    }
}

internal sealed record AccessToken(string Token, DateTimeOffset ExpiresAt);
