using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using TicketRush.BuildingBlocks.Http;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Identity.Tokens;

/// <summary>
/// How every incoming access token is checked. Needs only the public key, so the same rules work unchanged in a
/// service that can validate tokens but never mint them (Phase 5).
/// </summary>
internal sealed class JwtBearerSetup(JwtSigningKeys keys, IOptions<JwtOptions> jwtOptions, TimeProvider timeProvider)
    : IConfigureNamedOptions<JwtBearerOptions>
{
    /// <summary>Allowed difference between the issuer's clock and ours, for <c>exp</c> and <c>nbf</c>.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    public void Configure(string? name, JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (name != JwtBearerDefaults.AuthenticationScheme)
        {
            return;
        }

        // Keep the JWT claim names (sub, role...) instead of mapping them to long .NET ClaimTypes URIs.
        options.MapInboundClaims = false;

        // A failed check answers a bare 401 with WWW-Authenticate: Bearer. With details on, the header would say
        // *why* ("The signature is invalid", "The token expired at..."), which only helps someone forging tokens.
        options.IncludeErrorDetails = false;

        options.TokenValidationParameters = CreateValidationParameters(jwtOptions.Value, keys.ValidationKey, timeProvider);

        // Cookie mode: the browser app's access token arrives in the __Host-access cookie instead of the header.
        options.Events = new JwtBearerEvents { OnMessageReceived = ReadTokenFromCookie };
    }

    /// <summary>
    /// Uses the access-token cookie only when there is no Authorization header: an explicit header always wins, and
    /// such a request is a bearer request (no antiforgery check). A request authenticated by the cookie is marked, so
    /// CookieAntiforgeryFilter knows it needs an antiforgery token. The token goes through the same validation either way.
    /// </summary>
    internal static Task ReadTokenFromCookie(MessageReceivedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(context.Request.Headers.Authorization)
            && TokenCookies.ReadAccessToken(context.Request) is { } token)
        {
            context.Token = token;
            CookieAuthentication.MarkTokenFromCookie(context.HttpContext);
        }

        return Task.CompletedTask;
    }

    public void Configure(JwtBearerOptions options) => Configure(JwtBearerDefaults.AuthenticationScheme, options);

    /// <summary>The validation rules. Public key in, nothing secret needed.</summary>
    public static TokenValidationParameters CreateValidationParameters(JwtOptions jwt, SecurityKey publicKey, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(jwt);

        return new TokenValidationParameters
        {
            // Algorithm allow-list. The token's own header names its algorithm, and the attacker writes the header.
            // Without this, "alg": "none" (no signature) or "alg": "HS256" (an HMAC keyed with our *public* key, which
            // anyone can download) could be accepted. Only ES256 with our key gets through.
            ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
            IssuerSigningKey = publicKey,
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,

            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,

            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = ClockSkew,

            // exp/nbf are checked against the app's clock, the one that stamped them (tests use a fake one). The
            // built-in check reads DateTime.UtcNow, so it is replaced; IsWithinLifetime applies the same rules.
            LifetimeValidator = (notBefore, expires, _, parameters) =>
                IsWithinLifetime(notBefore, expires, timeProvider.GetUtcNow().UtcDateTime, parameters.ClockSkew),

            NameClaimType = AppClaims.Subject,
            RoleClaimType = AppClaims.Role,
        };
    }

    /// <summary>
    /// The library's lifetime rules (Validators.ValidateLifetime) on a given clock: an expiry is required; nbf must
    /// not be after exp; the token is refused if nbf is more than <paramref name="clockSkew"/> in the future or exp
    /// more than <paramref name="clockSkew"/> in the past.
    /// </summary>
    internal static bool IsWithinLifetime(DateTime? notBefore, DateTime? expires, DateTime utcNow, TimeSpan clockSkew)
    {
        if (expires is null)
        {
            return false;
        }

        if (notBefore is { } nbf && (nbf > expires || nbf > utcNow + clockSkew))
        {
            return false;
        }

        return expires >= utcNow - clockSkew;
    }
}
