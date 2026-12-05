using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

using TicketRush.Modules.Identity.Otp;

namespace TicketRush.Modules.Identity.Tests;

public sealed class OtpCodeHasherTests
{
    private static readonly byte[] Pepper = RandomNumberGenerator.GetBytes(32);

    [Fact]
    public void NewCode_is_always_six_ascii_digits()
    {
        for (int i = 0; i < 10_000; i++)
        {
            string code = OtpCodeHasher.NewCode();

            code.Length.ShouldBe(6);
            code.ShouldAllBe(c => char.IsAsciiDigit(c));
        }
    }

    [Fact]
    public void NewCode_keeps_leading_zeros()
    {
        // About 1 in 10 codes starts with 0; in 10,000 draws missing them all has probability 0.9^10000.
        Enumerable.Range(0, 10_000).Select(_ => OtpCodeHasher.NewCode()).ShouldContain(code => code[0] == '0');
    }

    [Fact]
    public void NewCode_is_not_repetitive()
    {
        string[] codes = Enumerable.Range(0, 1000).Select(_ => OtpCodeHasher.NewCode()).ToArray();

        // 1000 draws from 10^6 values: a handful of collisions at most, never a predictable sequence.
        codes.Distinct(StringComparer.Ordinal).Count().ShouldBeGreaterThan(990);
    }

    [Fact]
    public void Hash_is_hmac_sha256_of_the_code_keyed_with_the_pepper()
    {
        OtpCodeHasher hasher = new(Pepper);

        hasher.Hash("012345").ShouldBe(HMACSHA256.HashData(Pepper, Encoding.ASCII.GetBytes("012345")));
    }

    [Fact]
    public void Hash_is_not_a_plain_sha256_of_the_code()
    {
        new OtpCodeHasher(Pepper).Hash("012345").ShouldNotBe(SHA256.HashData(Encoding.ASCII.GetBytes("012345")));
    }

    [Fact]
    public void Hash_with_another_pepper_differs()
    {
        new OtpCodeHasher(Pepper).Hash("123456").ShouldNotBe(new OtpCodeHasher(RandomNumberGenerator.GetBytes(32)).Hash("123456"));
    }

    [Fact]
    public void Matches_accepts_the_right_code_and_rejects_others()
    {
        OtpCodeHasher hasher = new(Pepper);
        byte[] stored = hasher.Hash("654321");

        hasher.Matches("654321", stored).ShouldBeTrue();
        hasher.Matches("654320", stored).ShouldBeFalse();
        hasher.Matches("", stored).ShouldBeFalse();
    }

    [Fact]
    public void Matches_rejects_a_truncated_stored_hash()
    {
        OtpCodeHasher hasher = new(Pepper);

        hasher.Matches("654321", hasher.Hash("654321")[..16]).ShouldBeFalse();
    }

    [Fact]
    public void Constructor_rejects_a_pepper_shorter_than_32_bytes()
    {
        Should.Throw<ArgumentException>(() => new OtpCodeHasher(new byte[31]));
    }
}

public sealed class OtpOptionsTests
{
    [Fact]
    public void DecodePepper_accepts_32_or_more_bytes_of_base64()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);

        OtpOptions.DecodePepper(Convert.ToBase64String(bytes)).ShouldBe(bytes);
        OtpOptions.DecodePepper(Convert.ToBase64String(new byte[64])).ShouldNotBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not base64!")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==")] // 31 bytes
    public void DecodePepper_rejects_missing_malformed_or_short_values(string? pepper)
    {
        OtpOptions.DecodePepper(pepper).ShouldBeNull();
    }

    [Fact]
    public void Validator_message_names_the_setting_but_not_the_value()
    {
        ValidateOptionsResult result = new OtpOptionsValidator().Validate(null, new OtpOptions { Pepper = "c2hvcnQ=" });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Identity:Otp:Pepper");
        result.FailureMessage.ShouldNotContain("c2hvcnQ=");
    }

    [Fact]
    public void Rules_are_six_digits_five_minutes_five_attempts()
    {
        OtpRules.CodeLength.ShouldBe(6);
        OtpRules.CodeSpace.ShouldBe(1_000_000);
        OtpRules.Lifetime.ShouldBe(TimeSpan.FromMinutes(5));
        OtpRules.MaxAttempts.ShouldBe(5);
    }
}

public sealed class OtpEmailRateLimiterTests
{
    [Fact]
    public void Requests_are_limited_per_email_and_emails_are_independent()
    {
        using OtpEmailRateLimiter limiter = new(Options.Create(new OtpOptions { RequestsPerEmail = 2 }));

        limiter.TryAcquireRequest("ADA@EXAMPLE.COM").ShouldBeTrue();
        limiter.TryAcquireRequest("ADA@EXAMPLE.COM").ShouldBeTrue();
        limiter.TryAcquireRequest("ADA@EXAMPLE.COM").ShouldBeFalse();

        limiter.TryAcquireRequest("GRACE@EXAMPLE.COM").ShouldBeTrue();
    }

    [Fact]
    public void Verifications_have_their_own_counter()
    {
        using OtpEmailRateLimiter limiter = new(Options.Create(new OtpOptions { RequestsPerEmail = 1, VerificationsPerEmail = 1 }));

        limiter.TryAcquireRequest("ADA@EXAMPLE.COM").ShouldBeTrue();
        limiter.TryAcquireVerification("ADA@EXAMPLE.COM").ShouldBeTrue();
        limiter.TryAcquireVerification("ADA@EXAMPLE.COM").ShouldBeFalse();
    }
}
