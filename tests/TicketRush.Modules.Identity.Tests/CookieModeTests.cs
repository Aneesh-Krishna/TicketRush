using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;

using TicketRush.BuildingBlocks.Http;
using TicketRush.Modules.Identity.Features.RequestOtp;
using TicketRush.Modules.Identity.Features.VerifyOtp;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.Tests;

public sealed class TokenDeliveryTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("body", false)]
    [InlineData("cookie", true)]
    public void TryParse_accepts_the_two_modes(string? value, bool usesCookies)
    {
        TokenDelivery.TryParse(value, out TokenDelivery delivery).ShouldBeTrue();

        delivery.UsesCookies.ShouldBe(usesCookies);
    }

    [Theory]
    [InlineData("Cookie")]  // one spelling per mode
    [InlineData("COOKIE")]
    [InlineData("cookies")]
    [InlineData("bearer")]
    [InlineData("1")]
    [InlineData(" cookie")]
    public void TryParse_rejects_anything_else(string value)
    {
        TokenDelivery.TryParse(value, out _).ShouldBeFalse();
    }
}

public sealed class AccessTokenCookieReaderTests
{
    [Fact]
    public async Task ReadTokenFromCookie_uses_the_cookie_and_marks_the_request_when_there_is_no_header()
    {
        MessageReceivedContext context = Context(cookie: "cookie-token", authorization: null);

        await JwtBearerSetup.ReadTokenFromCookie(context);

        context.Token.ShouldBe("cookie-token");
        context.HttpContext.Items.Count.ShouldBe(1); // the CookieAuthentication mark
    }

    [Fact]
    public async Task ReadTokenFromCookie_ignores_the_cookie_when_an_authorization_header_is_present()
    {
        MessageReceivedContext context = Context(cookie: "cookie-token", authorization: "Bearer header-token");

        await JwtBearerSetup.ReadTokenFromCookie(context);

        context.Token.ShouldBeNull(); // the handler then reads the header itself
        context.HttpContext.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReadTokenFromCookie_does_nothing_without_a_cookie()
    {
        MessageReceivedContext context = Context(cookie: null, authorization: null);

        await JwtBearerSetup.ReadTokenFromCookie(context);

        context.Token.ShouldBeNull();
        CookieAuthentication.IsAuthenticatedByCookie(context.HttpContext).ShouldBeFalse();
    }

    private static MessageReceivedContext Context(string? cookie, string? authorization)
    {
        DefaultHttpContext http = new();
        if (cookie is not null)
        {
            http.Request.Headers.Cookie = $"{TokenCookies.AccessCookieName}={cookie}";
        }

        if (authorization is not null)
        {
            http.Request.Headers.Authorization = authorization;
        }

        AuthenticationScheme scheme = new(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));
        return new MessageReceivedContext(http, scheme, new JwtBearerOptions());
    }
}

public sealed class OtpRequestValidatorTests
{
    [Fact]
    public void RequestOtp_valid_email_passes()
    {
        new RequestOtpRequestValidator().Validate(new RequestOtpRequest("ada@example.com")).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void RequestOtp_invalid_email_fails(string email)
    {
        new RequestOtpRequestValidator().Validate(new RequestOtpRequest(email)).IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData("000000")]
    [InlineData("123456")]
    [InlineData("999999")]
    public void VerifyOtp_six_ascii_digits_pass(string code)
    {
        new VerifyOtpRequestValidator().Validate(new VerifyOtpRequest("ada@example.com", code)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12345a")]
    [InlineData(" 12345")]
    [InlineData("١٢٣٤٥٦")] // Arabic-Indic digits: \d would accept them
    public void VerifyOtp_anything_but_six_ascii_digits_fails_on_code(string code)
    {
        new VerifyOtpRequestValidator().Validate(new VerifyOtpRequest("ada@example.com", code))
            .Errors.ShouldContain(error => error.PropertyName == "Code");
    }
}
