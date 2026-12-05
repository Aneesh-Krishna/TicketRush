using System.Security.Cryptography;

using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Tests;

public sealed class RefreshTokenSecretTests
{
    [Fact]
    public void Create_returns_32_random_bytes_as_base64url_and_their_sha256()
    {
        (string token, byte[] hash) = RefreshTokenSecret.Create();

        byte[] secret = WebEncoders.Base64UrlDecode(token);
        secret.Length.ShouldBe(32);
        token.Length.ShouldBe(43);
        hash.ShouldBe(SHA256.HashData(secret));
    }

    [Fact]
    public void Create_never_repeats()
    {
        string[] tokens = Enumerable.Range(0, 1000).Select(_ => RefreshTokenSecret.Create().Token).ToArray();

        tokens.Distinct(StringComparer.Ordinal).Count().ShouldBe(tokens.Length);
    }

    [Fact]
    public void TryHash_of_a_created_token_matches_its_stored_hash()
    {
        (string token, byte[] hash) = RefreshTokenSecret.Create();

        RefreshTokenSecret.TryHash(token).ShouldBe(hash);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64url!")]
    [InlineData("c2hvcnQ")] // 5 bytes
    public void TryHash_rejects_anything_that_is_not_32_bytes_of_base64url(string token)
    {
        RefreshTokenSecret.TryHash(token).ShouldBeNull();
    }

    [Fact]
    public void TryHash_rejects_33_bytes()
    {
        RefreshTokenSecret.TryHash(WebEncoders.Base64UrlEncode(new byte[33])).ShouldBeNull();
    }

    [Fact]
    public void TryHash_rejects_overlong_input_without_decoding_it()
    {
        RefreshTokenSecret.TryHash(new string('A', RefreshTokenSecret.MaxEncodedLength + 1)).ShouldBeNull();
    }
}

public sealed class JwtSigningKeysTests
{
    [Fact]
    public void DescribeProblem_accepts_a_p256_private_key_in_either_pem_format()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        JwtSigningKeys.DescribeProblem(key.ExportPkcs8PrivateKeyPem()).ShouldBeNull();
        JwtSigningKeys.DescribeProblem(key.ExportECPrivateKeyPem()).ShouldBeNull();
    }

    [Fact]
    public void DescribeProblem_refuses_a_public_key()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        JwtSigningKeys.DescribeProblem(key.ExportSubjectPublicKeyInfoPem()).ShouldNotBeNull().ShouldContain("public key");
    }

    [Fact]
    public void DescribeProblem_refuses_another_curve()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP384);

        JwtSigningKeys.DescribeProblem(key.ExportPkcs8PrivateKeyPem()).ShouldNotBeNull().ShouldContain("P-256");
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a key")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----")]
    public void DescribeProblem_refuses_garbage(string pem)
    {
        JwtSigningKeys.DescribeProblem(pem).ShouldNotBeNull();
    }

    [Fact]
    public void ValidationKey_holds_no_private_key()
    {
        using JwtSigningKeys keys = NewKeys();

        // The validation key was built from the public parameters only: there is no private half to export or sign with.
        Should.Throw<CryptographicException>(() => keys.ValidationKey.ECDsa.ExportParameters(includePrivateParameters: true));
        keys.SigningCredentials.Algorithm.ShouldBe("ES256");
        keys.SigningCredentials.Key.KeyId.ShouldBe(keys.ValidationKey.KeyId);
    }

    [Fact]
    public async Task Issued_token_validates_with_the_public_key_only()
    {
        using JwtSigningKeys keys = NewKeys();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero));
        AccessTokenIssuer issuer = new(keys, Options.Create(Jwt()), time);

        AccessToken token = issuer.Issue(Guid.CreateVersion7(), ["Customer"], emailVerified: true);
        TokenValidationResult result = await new JsonWebTokenHandler().ValidateTokenAsync(
            token.Token, JwtBearerSetup.CreateValidationParameters(Jwt(), keys.ValidationKey, time));

        result.IsValid.ShouldBeTrue(result.Exception?.Message);
        token.ExpiresAt.ShouldBe(time.GetUtcNow() + TimeSpan.FromMinutes(10));
    }

    private static JwtOptions Jwt() => new()
    {
        Issuer = "https://issuer.test",
        Audience = "api.test",
        SigningKey = SharedPem,
    };

    private static readonly string SharedPem = NewPem();

    private static JwtSigningKeys NewKeys() => new(Options.Create(Jwt()));

    private static string NewPem()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return key.ExportPkcs8PrivateKeyPem();
    }
}

public sealed class JwtLifetimeTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Skew = TimeSpan.FromSeconds(30);

    [Fact]
    public void IsWithinLifetime_accepts_a_current_token() =>
        JwtBearerSetup.IsWithinLifetime(Now.AddMinutes(-1), Now.AddMinutes(9), Now, Skew).ShouldBeTrue();

    [Fact]
    public void IsWithinLifetime_requires_an_expiry() =>
        JwtBearerSetup.IsWithinLifetime(Now, expires: null, Now, Skew).ShouldBeFalse();

    [Theory]
    [InlineData(-29, true)]  // expired 29 s ago: inside the skew
    [InlineData(-30, true)]  // exactly at the skew
    [InlineData(-31, false)] // past it
    public void IsWithinLifetime_allows_30_seconds_of_skew_after_expiry(int secondsFromNow, bool expected) =>
        JwtBearerSetup.IsWithinLifetime(Now.AddMinutes(-10), Now.AddSeconds(secondsFromNow), Now, Skew).ShouldBe(expected);

    [Theory]
    [InlineData(29, true)]
    [InlineData(31, false)]
    public void IsWithinLifetime_allows_30_seconds_of_skew_before_not_before(int secondsFromNow, bool expected) =>
        JwtBearerSetup.IsWithinLifetime(Now.AddSeconds(secondsFromNow), Now.AddMinutes(10), Now, Skew).ShouldBe(expected);

    [Fact]
    public void IsWithinLifetime_refuses_not_before_after_expiry() =>
        JwtBearerSetup.IsWithinLifetime(Now.AddMinutes(5), Now.AddMinutes(1), Now, Skew).ShouldBeFalse();
}
