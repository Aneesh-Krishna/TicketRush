using System.Security.Claims;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;

using TicketRush.Modules.Identity.External;
using TicketRush.Modules.Identity.Features.GoogleSignIn;

namespace TicketRush.Modules.Identity.Tests;

public sealed class ReturnUrlAllowListTests
{
    private const string Allowed = "https://app.ticketrush.test/auth/google";

    private static ReturnUrlAllowList AllowList(params string[] urls) =>
        new(Options.Create(new GoogleSignInOptions { AllowedReturnUrls = [.. urls.Select(url => new Uri(url))] }));

    [Theory]
    [InlineData(Allowed)]
    [InlineData("HTTPS://APP.TICKETRUSH.TEST/auth/google")] // scheme and host are case-insensitive
    [InlineData("https://app.ticketrush.test:443/auth/google")] // the default port, spelled out
    public void Match_accepts_the_listed_url(string returnUrl) =>
        AllowList(Allowed).Match(returnUrl).ShouldNotBeNull();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/auth/google")] // relative
    [InlineData("//evil.example/auth/google")] // protocol-relative
    [InlineData("https://evil.example/auth/google")]
    [InlineData("https://app.ticketrush.test.evil.example/auth/google")] // prefix of the host
    [InlineData("https://app.ticketrush.test@evil.example/auth/google")] // user info: the host is evil.example
    [InlineData("https://evil.example@app.ticketrush.test/auth/google")] // user info on the right host
    [InlineData("http://app.ticketrush.test/auth/google")] // other scheme
    [InlineData("https://app.ticketrush.test:8443/auth/google")] // other port
    [InlineData("https://app.ticketrush.test/auth/google/extra")] // longer path
    [InlineData("https://app.ticketrush.test/auth/GOOGLE")] // paths are case-sensitive
    [InlineData("https://app.ticketrush.test/auth/google?next=https://evil.example")] // query
    [InlineData("https://app.ticketrush.test/auth/google#frag")] // fragment
    [InlineData("javascript:alert(1)")]
    public void Match_refuses_anything_else(string? returnUrl) =>
        AllowList(Allowed).Match(returnUrl).ShouldBeNull();

    [Fact]
    public void Match_refuses_an_overlong_url() =>
        AllowList(Allowed).Match(Allowed + new string('a', ReturnUrlAllowList.MaxLength)).ShouldBeNull();

    [Fact]
    public void Match_refuses_everything_when_the_list_is_empty() =>
        AllowList().Match(Allowed).ShouldBeNull();

    [Theory]
    [InlineData("https://app.example/cb", true)]
    [InlineData("http://localhost:5173/cb", true)]
    [InlineData("http://127.0.0.1:5173/cb", true)]
    [InlineData("http://app.example/cb", false)] // plain http off loopback
    [InlineData("https://app.example/cb?x=1", false)]
    [InlineData("https://app.example/cb#x", false)]
    [InlineData("https://user@app.example/cb", false)]
    [InlineData("ftp://app.example/cb", false)]
    public void IsValidEntry_accepts_only_https_or_loopback_http_without_extras(string url, bool valid) =>
        ReturnUrlAllowList.IsValidEntry(new Uri(url)).ShouldBe(valid);

    [Fact]
    public void WithParameter_appends_one_escaped_query_parameter() =>
        ReturnUrlAllowList.WithParameter(new Uri(Allowed), "code", "a+b/c=")
            .ShouldBe("https://app.ticketrush.test/auth/google?code=a%2Bb%2Fc%3D");
}

public sealed class GoogleSignInOptionsValidatorTests
{
    private static GoogleSignInOptions Valid(Uri? metadataAddress = null) => new()
    {
        ClientId = "client-id",
        ClientSecret = "client-secret",
        AllowedReturnUrls = [new Uri("https://app.example/auth/google")],
        MetadataAddress = metadataAddress,
    };

    private static ValidateOptionsResult Validate(GoogleSignInOptions options, string environment) =>
        new GoogleSignInOptionsValidator(new HostingEnvironment { EnvironmentName = environment }).Validate(null, options);

    [Fact]
    public void Valid_settings_pass() =>
        Validate(Valid(), Environments.Production).Succeeded.ShouldBeTrue();

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Development")]
    public void MetadataAddress_outside_Testing_fails(string environment)
    {
        ValidateOptionsResult result = Validate(Valid(new Uri("https://oidc.fake.test/.well-known/openid-configuration")), environment);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("MetadataAddress");
    }

    [Fact]
    public void MetadataAddress_in_Testing_passes() =>
        Validate(Valid(new Uri("https://oidc.fake.test/.well-known/openid-configuration")), GoogleSignInOptions.TestingEnvironment)
            .Succeeded.ShouldBeTrue();

    [Theory]
    [InlineData(null, "client-secret", "ClientId")]
    [InlineData(" ", "client-secret", "ClientId")]
    [InlineData("client-id", null, "ClientSecret")]
    [InlineData("client-id", "", "ClientSecret")]
    public void Missing_credentials_fail(string? clientId, string? clientSecret, string expected)
    {
        ValidateOptionsResult result = Validate(
            new GoogleSignInOptions { ClientId = clientId, ClientSecret = clientSecret, AllowedReturnUrls = Valid().AllowedReturnUrls },
            Environments.Production);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain(expected);
    }

    [Fact]
    public void Failure_message_never_contains_the_secret()
    {
        GoogleSignInOptions options = new() { ClientId = "", ClientSecret = "super-secret-value", AllowedReturnUrls = [] };

        Validate(options, Environments.Production).FailureMessage.ShouldNotBeNull().ShouldNotContain("super-secret-value");
    }

    [Fact]
    public void Empty_allow_list_fails()
    {
        ValidateOptionsResult result = Validate(
            new GoogleSignInOptions { ClientId = "id", ClientSecret = "secret", AllowedReturnUrls = [] }, Environments.Production);

        result.FailureMessage.ShouldNotBeNull().ShouldContain("AllowedReturnUrls");
    }

    [Fact]
    public void Invalid_allow_list_entry_fails()
    {
        ValidateOptionsResult result = Validate(
            new GoogleSignInOptions { ClientId = "id", ClientSecret = "secret", AllowedReturnUrls = [new Uri("http://app.example/cb")] },
            Environments.Production);

        result.FailureMessage.ShouldNotBeNull().ShouldContain("AllowedReturnUrls");
    }
}

public sealed class GoogleIdentityTests
{
    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(claim => new Claim(claim.Type, claim.Value)), "test"));

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)] // an older string form
    [InlineData("false", false)]
    [InlineData("yes", false)]
    [InlineData("1", false)]
    [InlineData("", false)]
    public void From_reads_email_verified_strictly(string value, bool expected) =>
        GoogleIdentity.From(Principal(("sub", "123"), ("email", "a@example.com"), ("email_verified", value)))
            .EmailVerified.ShouldBe(expected);

    [Fact]
    public void From_treats_a_missing_email_verified_as_not_verified() =>
        GoogleIdentity.From(Principal(("sub", "123"), ("email", "a@example.com"))).EmailVerified.ShouldBeFalse();

    [Fact]
    public void From_reads_sub_and_email()
    {
        GoogleIdentity identity = GoogleIdentity.From(Principal(("sub", "123"), ("email", "a@example.com"), ("email_verified", "true")));

        identity.Subject.ShouldBe("123");
        identity.Email.ShouldBe("a@example.com");
    }
}
