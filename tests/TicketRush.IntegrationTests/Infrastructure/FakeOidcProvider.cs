using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace TicketRush.IntegrationTests.Infrastructure;

/// <summary>
/// A tiny OpenID Connect issuer standing in for Google: discovery, JWKS and a token endpoint. It is a minimal ASP.NET
/// Core app on <see cref="TestServer"/> (in memory, no port, no network): the Api's OIDC handler reaches it through
/// its back-channel HttpClient (<see cref="Handler"/>), and its MetadataAddress points here only in tests
/// (<c>Identity:Google:MetadataAddress</c>, refused at startup outside the Testing environment).
/// <para>
/// A test plays the browser and Google's login page: it reads code_challenge and nonce from the Api's redirect, calls
/// <see cref="Authorize"/> with the ID token it wants Google to return, and gets an authorization code. When the Api
/// redeems that code, the token endpoint checks <c>SHA-256(code_verifier) == code_challenge</c> (proving PKCE) and the
/// client credentials, then returns that ID token.
/// </para>
/// </summary>
public sealed class FakeOidcProvider : IAsyncDisposable
{
    public const string Issuer = "https://oidc.fake.test";
    public const string ClientId = "ticketrush-test-client.apps.fake.test";

    /// <summary>A test value, not a secret: it only ever reaches this fake.</summary>
    public const string ClientSecret = "fake-client-secret";

    public const string KeyId = "fake-signing-key";

    public static readonly Uri MetadataAddress = new($"{Issuer}/.well-known/openid-configuration");

    private readonly ConcurrentDictionary<string, PendingCode> _codes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _redeemed = new(StringComparer.Ordinal);
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly WebApplication _app;

    public FakeOidcProvider()
    {
        SigningKey = new RsaSecurityKey(_rsa) { KeyId = KeyId };

        WebApplicationBuilder builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        _app = builder.Build();
        ((IApplicationBuilder)_app).Run(HandleAsync);

        // TestServer starts synchronously (nothing to bind), so this never blocks on I/O.
        _app.StartAsync().GetAwaiter().GetResult();
        Handler = _app.GetTestServer().CreateHandler();
    }

    /// <summary>For the Api's OIDC back channel: every discovery, JWKS and token request lands here.</summary>
    public HttpMessageHandler Handler { get; }

    /// <summary>The key the published JWKS holds: tokens signed with it validate.</summary>
    public SecurityKey SigningKey { get; }

    /// <summary>Token endpoint calls that failed a check (bad verifier, client, code or redirect_uri), with the reason.</summary>
    public ConcurrentQueue<string> TokenErrors { get; } = new();

    /// <summary>
    /// "Signs the user in at Google": records the PKCE challenge and redirect URI of this authorization request and
    /// the ID token to hand out, and returns the authorization code.
    /// </summary>
    public string Authorize(string codeChallenge, string redirectUri, string idToken)
    {
        string code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _codes[code] = new PendingCode(codeChallenge, redirectUri, idToken);
        return code;
    }

    /// <summary>True once the Api redeemed <paramref name="code"/> with the verifier matching its challenge.</summary>
    public bool WasRedeemedWithValidPkce(string code) => _redeemed.ContainsKey(code);

    /// <summary>An ID token as Google would issue it, signed with <see cref="SigningKey"/> unless another key is given.</summary>
    public string CreateIdToken(IdTokenSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        Dictionary<string, object> claims = new(StringComparer.Ordinal)
        {
            ["sub"] = spec.Subject,
            ["email"] = spec.Email,
            ["email_verified"] = spec.EmailVerified,
            ["name"] = "Test User",
        };
        if (spec.Nonce is not null)
        {
            claims["nonce"] = spec.Nonce;
        }

        // Every time claim set explicitly from the test's clock: the library's defaults would read the real one.
        JsonWebTokenHandler handler = new() { SetDefaultTimesOnTokenCreation = false };
        return handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = spec.Issuer,
            Audience = spec.Audience,
            IssuedAt = spec.IssuedAt.UtcDateTime,
            NotBefore = spec.IssuedAt.UtcDateTime,
            Expires = spec.Expires.UtcDateTime,
            Claims = claims,
            SigningCredentials = new SigningCredentials(spec.SigningKey ?? SigningKey, SecurityAlgorithms.RsaSha256),
        });
    }

    /// <summary>A key nobody published, with the same kid as the real one (so only the signature check can catch it).</summary>
    public static SecurityKey ForeignKey() => new RsaSecurityKey(RSA.Create(2048)) { KeyId = KeyId };

    private async Task HandleAsync(HttpContext context)
    {
        switch (context.Request.Path.Value)
        {
            case "/.well-known/openid-configuration":
                await context.Response.WriteAsJsonAsync(new Dictionary<string, object>
                {
                    ["issuer"] = Issuer,
                    ["authorization_endpoint"] = $"{Issuer}/authorize",
                    ["token_endpoint"] = $"{Issuer}/token",
                    ["jwks_uri"] = $"{Issuer}/jwks",
                    ["response_types_supported"] = new[] { "code" },
                    ["subject_types_supported"] = new[] { "public" },
                    ["id_token_signing_alg_values_supported"] = new[] { "RS256" },
                    ["code_challenge_methods_supported"] = new[] { "S256" },
                });
                return;

            case "/jwks":
                // The public half only (ExportParameters(false)): n and e, never d, p, q.
                RSAParameters key = _rsa.ExportParameters(includePrivateParameters: false);
                await context.Response.WriteAsJsonAsync(new
                {
                    keys = new[]
                    {
                        new Dictionary<string, string>
                        {
                            ["kty"] = "RSA",
                            ["use"] = "sig",
                            ["alg"] = "RS256",
                            ["kid"] = KeyId,
                            ["n"] = Base64UrlEncoder.Encode(key.Modulus),
                            ["e"] = Base64UrlEncoder.Encode(key.Exponent),
                        },
                    },
                });
                return;

            case "/token" when HttpMethods.IsPost(context.Request.Method):
                await TokenAsync(context);
                return;

            default:
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
        }
    }

    private async Task TokenAsync(HttpContext context)
    {
        IFormCollection form = await context.Request.ReadFormAsync();
        string code = form["code"].ToString();

        if (form["grant_type"] != "authorization_code")
        {
            await RefuseAsync(context, "grant_type is not authorization_code");
            return;
        }

        if (form["client_id"] != ClientId || form["client_secret"] != ClientSecret)
        {
            await RefuseAsync(context, "wrong client credentials");
            return;
        }

        // Codes work once, like Google's.
        if (!_codes.TryRemove(code, out PendingCode? pending))
        {
            await RefuseAsync(context, "unknown or used code");
            return;
        }

        if (form["redirect_uri"] != pending.RedirectUri)
        {
            await RefuseAsync(context, "redirect_uri differs from the authorization request");
            return;
        }

        // PKCE: only the party that made the challenge knows the verifier. A stolen code alone is useless.
        if (!PkceMatches(form["code_verifier"].ToString(), pending.CodeChallenge))
        {
            await RefuseAsync(context, "code_verifier does not match code_challenge");
            return;
        }

        _redeemed[code] = true;
        await context.Response.WriteAsJsonAsync(new Dictionary<string, object>
        {
            ["access_token"] = "fake-google-access-token",
            ["token_type"] = "Bearer",
            ["expires_in"] = 3600,
            ["id_token"] = pending.IdToken,
        });
    }

    private async Task RefuseAsync(HttpContext context, string error)
    {
        TokenErrors.Enqueue(error);
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { error = "invalid_grant", error_description = error });
    }

    /// <summary>RFC 7636 S256: BASE64URL(SHA256(ASCII(code_verifier))) == code_challenge.</summary>
    private static bool PkceMatches(string verifier, string challenge) =>
        !string.IsNullOrEmpty(verifier)
        && Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) == challenge;

    public async ValueTask DisposeAsync()
    {
        Handler.Dispose();
        await _app.DisposeAsync();
        _rsa.Dispose();
    }

    private sealed record PendingCode(string CodeChallenge, string RedirectUri, string IdToken);
}

/// <summary>What the fake Google puts in an ID token. Tests start from a valid one and change one thing.</summary>
public sealed record IdTokenSpec(
    string Issuer,
    string Audience,
    string Subject,
    string Email,
    object EmailVerified,
    string? Nonce,
    DateTimeOffset IssuedAt,
    DateTimeOffset Expires,
    SecurityKey? SigningKey = null);
