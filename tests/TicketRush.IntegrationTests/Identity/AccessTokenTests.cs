using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

/// <summary>
/// The access token: what login puts in it, and which tokens the Api refuses. Forged tokens are signed with the
/// test run's real key (<see cref="TicketRushApiFactory.JwtSigningKeyPem"/>) unless the test is about the key or the
/// algorithm, so each test changes exactly one thing about an otherwise valid token.
/// </summary>
public sealed class AccessTokenTests(PostgresFixture postgres) : IdentityTest(postgres)
{
    private const string Email = "ada@example.com";
    private const string Protected = TestPipelineStartupFilter.ProtectedPath;

    // ---- What login issues ----

    [Fact]
    public async Task Login_returns_a_bearer_access_token_valid_for_10_minutes()
    {
        await RegisterConfirmedAsync(Email);

        AuthTokens tokens = await LoginForTokensAsync(Email);

        tokens.TokenType.ShouldBe("Bearer");
        tokens.ExpiresIn.ShouldBe(600);
        JsonWebToken jwt = new(tokens.AccessToken);
        jwt.ValidTo.ShouldBe(TicketRushApiFactory.StartTime.UtcDateTime + TimeSpan.FromMinutes(10));
        jwt.IssuedAt.ShouldBe(TicketRushApiFactory.StartTime.UtcDateTime);
        jwt.Issuer.ShouldBe(TicketRushApiFactory.JwtIssuer);
        jwt.Audiences.ShouldBe([TicketRushApiFactory.JwtAudience]);
    }

    [Fact]
    public async Task Login_access_token_is_es256_with_a_key_id()
    {
        await RegisterConfirmedAsync(Email);

        JsonWebToken jwt = new((await LoginForTokensAsync(Email)).AccessToken);

        jwt.Alg.ShouldBe("ES256");
        jwt.Kid.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Login_access_token_carries_only_sub_jti_role_and_email_verified()
    {
        Guid userId = await RegisterConfirmedAsync(Email);

        AuthTokens tokens = await LoginForTokensAsync(Email);

        JsonWebToken jwt = new(tokens.AccessToken);
        jwt.Subject.ShouldBe(userId.ToString());
        jwt.Id.ShouldNotBeNullOrEmpty();
        jwt.GetPayloadValue<bool>("email_verified").ShouldBeTrue();
        jwt.Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).ShouldBe(["Customer"]);

        string[] names = jwt.Claims.Select(claim => claim.Type).Distinct().Order(StringComparer.Ordinal).ToArray();
        names.ShouldBe(["aud", "email_verified", "exp", "iat", "iss", "jti", "nbf", "role", "sub"]);
        DecodedPayload(tokens.AccessToken).ShouldNotContain(Email);
    }

    [Fact]
    public async Task Login_every_access_token_has_its_own_jti()
    {
        await RegisterConfirmedAsync(Email);

        string first = new JsonWebToken((await LoginForTokensAsync(Email)).AccessToken).Id;
        string second = new JsonWebToken((await LoginForTokensAsync(Email)).AccessToken).Id;

        first.ShouldNotBe(second);
    }

    // ---- Accepted ----

    [Fact]
    public async Task Valid_access_token_passes_the_fallback_policy()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens tokens = await LoginForTokensAsync(Email);

        using HttpResponseMessage response = await GetWithTokenAsync(Protected, tokens.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("secret");
    }

    [Fact]
    public async Task Forged_test_helper_token_with_the_real_key_is_accepted()
    {
        // Guards the helper: if this fails, every "refused" test below would pass for the wrong reason.
        (await StatusOf(GetWithTokenAsync(Protected, Forge()))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Role_claim_drives_policies_customer_is_forbidden_admin_is_allowed()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens customer = await LoginForTokensAsync(Email);

        (await StatusOf(GetWithTokenAsync(TestPipelineStartupFilter.AdminPath, customer.AccessToken))).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusOf(GetWithTokenAsync(TestPipelineStartupFilter.AdminPath, Forge(roles: ["Admin"])))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Access_token_is_accepted_within_the_30_second_clock_skew()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens tokens = await LoginForTokensAsync(Email);

        Time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(29));

        (await StatusOf(GetWithTokenAsync(Protected, tokens.AccessToken))).ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/api/v1/does-not-exist")]
    [InlineData("/api/v2/catalog/ping")]
    [InlineData("/api/catalog/ping")]
    public async Task Signed_in_caller_gets_404_for_a_route_that_does_not_exist(string path)
    {
        // Anonymous callers get 401 here (AuthorizationTests, ApiVersioningTests): they can't map the routes.
        using HttpResponseMessage response = await GetWithTokenAsync(path, Forge());

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---- Refused: every one is a bare 401 ----

    [Fact]
    public async Task Expired_access_token_returns_401()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens tokens = await LoginForTokensAsync(Email);

        Time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(31));

        (await StatusOf(GetWithTokenAsync(Protected, tokens.AccessToken))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Forged_expired_token_returns_401()
    {
        DateTime now = TicketRushApiFactory.StartTime.UtcDateTime;

        string token = Forge(issuedAt: now - TimeSpan.FromHours(1), expires: now - TimeSpan.FromMinutes(1));

        (await StatusOf(GetWithTokenAsync(Protected, token))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token_not_valid_yet_returns_401()
    {
        DateTime now = TicketRushApiFactory.StartTime.UtcDateTime;

        string token = Forge(issuedAt: now + TimeSpan.FromMinutes(5), expires: now + TimeSpan.FromMinutes(15));

        (await StatusOf(GetWithTokenAsync(Protected, token))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token_without_an_expiry_returns_401()
    {
        (await StatusOf(GetWithTokenAsync(Protected, Forge(omitExpiry: true)))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Tampered_signature_returns_401()
    {
        await RegisterConfirmedAsync(Email);
        string[] parts = (await LoginForTokensAsync(Email)).AccessToken.Split('.');

        // Flip one bit in the middle of the signature (the last character carries padding bits, so not that one).
        byte[] signature = Base64UrlEncoder.DecodeBytes(parts[2]);
        signature[signature.Length / 2] ^= 0x01;
        string tampered = $"{parts[0]}.{parts[1]}.{Base64UrlEncoder.Encode(signature)}";

        (await StatusOf(GetWithTokenAsync(Protected, tampered))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Tampered_payload_returns_401()
    {
        await RegisterConfirmedAsync(Email);
        string[] parts = (await LoginForTokensAsync(Email)).AccessToken.Split('.');

        // Promote ourselves to Admin and keep the original signature.
        string payload = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1])).Replace("\"Customer\"", "\"Admin\"", StringComparison.Ordinal);
        string tampered = $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";

        (await StatusOf(GetWithTokenAsync(TestPipelineStartupFilter.AdminPath, tampered))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Alg_none_token_returns_401()
    {
        // An unsigned token: header says "none", signature is empty. Classic attack on validators that trust the header.
        string header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");
        string payload = Base64UrlEncoder.Encode(JsonSerializer.Serialize(ValidPayload()));

        (await StatusOf(GetWithTokenAsync(Protected, $"{header}.{payload}."))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Hs256_token_keyed_with_the_public_key_returns_401()
    {
        // Algorithm confusion: the attacker knows the public key (it's public), uses its bytes as an HMAC secret and
        // sets alg to HS256. A validator that picks the algorithm from the header would verify it with that same key.
        using ECDsa key = ECDsa.Create();
        key.ImportFromPem(TicketRushApiFactory.JwtSigningKeyPem);
        byte[] publicKeyBytes = Encoding.UTF8.GetBytes(key.ExportSubjectPublicKeyInfoPem());

        string token = Forge(credentials: new SigningCredentials(new SymmetricSecurityKey(publicKeyBytes), SecurityAlgorithms.HmacSha256));

        (await StatusOf(GetWithTokenAsync(Protected, token))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Hs256_token_with_any_secret_returns_401()
    {
        string token = Forge(credentials: new SigningCredentials(new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)), SecurityAlgorithms.HmacSha256));

        (await StatusOf(GetWithTokenAsync(Protected, token))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Es256_token_signed_with_another_key_returns_401()
    {
        using ECDsa otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        string token = Forge(credentials: new SigningCredentials(Uncached(new ECDsaSecurityKey(otherKey)), SecurityAlgorithms.EcdsaSha256));

        (await StatusOf(GetWithTokenAsync(Protected, token))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Wrong_issuer_returns_401()
    {
        (await StatusOf(GetWithTokenAsync(Protected, Forge(issuer: "https://evil.example/identity")))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Wrong_audience_returns_401()
    {
        (await StatusOf(GetWithTokenAsync(Protected, Forge(audience: "some-other-api")))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("not-a-jwt")]
    [InlineData("a.b.c")]
    public async Task Garbage_bearer_token_returns_401(string token)
    {
        (await StatusOf(GetWithTokenAsync(Protected, token))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refused_token_challenge_does_not_say_why()
    {
        using HttpResponseMessage response = await GetWithTokenAsync(Protected, Forge(audience: "some-other-api"));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        string challenge = response.Headers.WwwAuthenticate.ToString();
        challenge.ShouldStartWith("Bearer");
        challenge.ShouldNotContain("error_description");
        challenge.ShouldNotContain("audience", Case.Insensitive);
    }

    // ---- Helpers ----

    /// <summary>A token like the Api's, with one thing changed. Defaults produce a valid token.</summary>
    private static string Forge(
        string issuer = TicketRushApiFactory.JwtIssuer,
        string audience = TicketRushApiFactory.JwtAudience,
        string[]? roles = null,
        DateTime? issuedAt = null,
        DateTime? expires = null,
        bool omitExpiry = false,
        SigningCredentials? credentials = null)
    {
        DateTime iat = issuedAt ?? TicketRushApiFactory.StartTime.UtcDateTime;
        using ECDsa realKey = ECDsa.Create();
        realKey.ImportFromPem(TicketRushApiFactory.JwtSigningKeyPem);
        credentials ??= new SigningCredentials(Uncached(new ECDsaSecurityKey(realKey)), SecurityAlgorithms.EcdsaSha256);

        SecurityTokenDescriptor descriptor = new()
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = iat,
            NotBefore = iat,
            Expires = omitExpiry ? null : expires ?? iat + TimeSpan.FromMinutes(10),
            SigningCredentials = credentials,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = Guid.CreateVersion7().ToString(),
                ["jti"] = Guid.NewGuid().ToString("N"),
                ["role"] = roles ?? ["Customer"],
                ["email_verified"] = true,
            },
        };

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
    }

    // IdentityModel's default CryptoProviderFactory caches signature providers process-wide by key thumbprint; the
    // ECDsa here is disposed after each token, so a later token with the same key must not get the cached provider.
    private static ECDsaSecurityKey Uncached(ECDsaSecurityKey key)
    {
        key.CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false };
        return key;
    }

    private static Dictionary<string, object> ValidPayload()
    {
        long iat = TicketRushApiFactory.StartTime.ToUnixTimeSeconds();
        return new Dictionary<string, object>
        {
            ["iss"] = TicketRushApiFactory.JwtIssuer,
            ["aud"] = TicketRushApiFactory.JwtAudience,
            ["sub"] = Guid.CreateVersion7().ToString(),
            ["role"] = new[] { "Admin" },
            ["iat"] = iat,
            ["nbf"] = iat,
            ["exp"] = iat + 600,
        };
    }

    private static string DecodedPayload(string jwt) => Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(jwt.Split('.')[1]));
}
