using TicketRush.Modules.Identity.Accounts;

namespace TicketRush.Modules.Identity.Tests;

public sealed class TokenEncodingTests
{
    // Standard Base64 with every character that breaks in a URL: '+', '/' and '=' padding.
    private const string IdentityStyleToken = "CfDJ8+abc/def==";

    [Fact]
    public void Encode_then_TryDecode_returns_the_original_token()
    {
        TokenEncoding.TryDecode(TokenEncoding.Encode(IdentityStyleToken)).ShouldBe(IdentityStyleToken);
    }

    [Fact]
    public void Encode_produces_only_url_safe_characters()
    {
        string encoded = TokenEncoding.Encode(IdentityStyleToken);

        encoded.ShouldAllBe(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');
        Uri.EscapeDataString(encoded).ShouldBe(encoded);
    }

    [Theory]
    [InlineData("not base64url!")]
    [InlineData("abc$")]
    [InlineData("A")] // a length no Base64 string can have
    public void TryDecode_of_something_that_is_not_base64url_returns_null(string encoded)
    {
        TokenEncoding.TryDecode(encoded).ShouldBeNull();
    }
}
