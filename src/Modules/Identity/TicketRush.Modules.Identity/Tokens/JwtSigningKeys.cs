using System.Security.Cryptography;

using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace TicketRush.Modules.Identity.Tokens;

/// <summary>
/// The ES256 key pair, loaded once from <see cref="JwtOptions.SigningKey"/>.
/// <para>
/// <b>Asymmetric on purpose.</b> With HS256 every service that checks a token holds the same secret that mints them,
/// so any of them could forge tokens. With ES256 only Identity holds the private key; everyone else (the Api's own
/// JwtBearer handler today, the Phase 5 services tomorrow) validates with <see cref="ValidationKey"/>, which is built
/// from the public half only and cannot sign.
/// </para>
/// </summary>
internal sealed class JwtSigningKeys : IDisposable
{
    private readonly ECDsa _privateKey;
    private readonly ECDsa _publicKey;

    public JwtSigningKeys(IOptions<JwtOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // JwtOptionsValidator already ran (ValidateOnStart), so the PEM is a P-256 private key.
        _privateKey = ECDsa.Create();
        _privateKey.ImportFromPem(options.Value.SigningKey);

        _publicKey = ECDsa.Create(_privateKey.ExportParameters(includePrivateParameters: false));

        // Each key gets its own CryptoProviderFactory. The default one is static and caches signature providers by
        // key thumbprint for the whole process: after this instance is disposed (host shutdown, or one test's Api),
        // a new instance with the same key would be handed a cached provider wrapping our disposed ECDsa.
        ECDsaSecurityKey validationKey = new(_publicKey) { CryptoProviderFactory = new CryptoProviderFactory() };

        // kid = RFC 7638 JWK thumbprint of the public key: stable for a key, different for the next one. When keys
        // rotate (JWKS, see the plan's security checklist), validators pick the right key by this id.
        string keyId = Base64UrlEncoder.Encode(validationKey.ComputeJwkThumbprint());
        validationKey.KeyId = keyId;
        ValidationKey = validationKey;

        SigningCredentials = new SigningCredentials(
            new ECDsaSecurityKey(_privateKey) { KeyId = keyId, CryptoProviderFactory = new CryptoProviderFactory() },
            SecurityAlgorithms.EcdsaSha256);
    }

    /// <summary>The private key with ES256. Only <see cref="AccessTokenIssuer"/> uses it.</summary>
    public SigningCredentials SigningCredentials { get; }

    /// <summary>The public key only: what every validator gets.</summary>
    public ECDsaSecurityKey ValidationKey { get; }

    public void Dispose()
    {
        _privateKey.Dispose();
        _publicKey.Dispose();
    }

    /// <summary>Null if <paramref name="pem"/> is a usable ES256 private key, otherwise what is wrong with it.</summary>
    internal static string? DescribeProblem(string pem)
    {
        using ECDsa key = ECDsa.Create();
        try
        {
            key.ImportFromPem(pem);
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            // ImportFromPem throws ArgumentException for a PEM that isn't an EC key (e.g. RSA) or isn't PEM at all.
            return "is not a PEM-encoded EC private key.";
        }

        ECParameters parameters;
        try
        {
            parameters = key.ExportParameters(includePrivateParameters: true);
        }
        catch (CryptographicException)
        {
            return "is a public key; signing needs the private key.";
        }

        if (parameters.D is null)
        {
            return "is a public key; signing needs the private key.";
        }

        // ES256 is ECDSA on P-256 with SHA-256 (RFC 7518 §3.4). Another curve would sign as ES384/ES512 and every
        // validator (ValidAlgorithms = ES256) would refuse the tokens.
        return parameters.Curve.Oid.Value == ECCurve.NamedCurves.nistP256.Oid.Value
            ? null
            : "must be on the P-256 curve (ES256).";
    }
}
