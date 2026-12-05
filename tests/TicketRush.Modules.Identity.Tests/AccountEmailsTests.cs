using Microsoft.Extensions.Options;

using TicketRush.BuildingBlocks.Email;
using TicketRush.Modules.Identity.Accounts;

namespace TicketRush.Modules.Identity.Tests;

public sealed class AccountEmailsTests
{
    private static readonly Guid UserId = new("0193b6f0-1234-7000-8000-00000000abcd");

    [Fact]
    public void ConfirmEmail_links_to_the_web_apps_confirm_page_with_user_id_and_token()
    {
        EmailMessage message = Emails("https://app.ticketrush.test").ConfirmEmail("ada@example.com", UserId, "tok_en-123");

        message.To.ShouldBe("ada@example.com");
        message.Subject.ShouldBe(AccountEmails.ConfirmEmailSubject);
        message.TextBody.ShouldContain($"https://app.ticketrush.test/confirm-email?userId={UserId}&token=tok_en-123");
    }

    [Fact]
    public void ResetPassword_links_to_the_web_apps_reset_page_with_user_id_and_token()
    {
        EmailMessage message = Emails("https://app.ticketrush.test").ResetPassword("ada@example.com", UserId, "tok");

        message.Subject.ShouldBe(AccountEmails.ResetPasswordSubject);
        message.TextBody.ShouldContain($"https://app.ticketrush.test/reset-password?userId={UserId}&token=tok");
    }

    [Fact]
    public void SignInCode_carries_the_code_and_no_link()
    {
        EmailMessage message = AccountEmails.SignInCode("ada@example.com", "042917");

        message.To.ShouldBe("ada@example.com");
        message.Subject.ShouldBe(AccountEmails.SignInCodeSubject);
        message.TextBody.ShouldContain("042917");
        message.TextBody.ShouldContain("5 minutes");
        message.TextBody.ShouldNotContain("http");
    }

    [Fact]
    public void AlreadyRegistered_links_to_forgot_password_and_carries_no_token()
    {
        EmailMessage message = Emails("https://app.ticketrush.test").AlreadyRegistered("ada@example.com");

        message.Subject.ShouldBe(AccountEmails.AlreadyRegisteredSubject);
        message.TextBody.ShouldContain("https://app.ticketrush.test/forgot-password");
        message.TextBody.ShouldNotContain("token=");
    }

    [Theory]
    [InlineData("https://app.ticketrush.test/")]
    [InlineData("https://app.ticketrush.test/web")]
    public void Links_handle_a_trailing_slash_and_a_base_path(string baseUrl)
    {
        EmailMessage message = Emails(baseUrl).ConfirmEmail("ada@example.com", UserId, "tok");

        message.TextBody.ShouldContain($"{baseUrl.TrimEnd('/')}/confirm-email?userId=");
        message.TextBody.ShouldNotContain("//confirm-email");
    }

    [Fact]
    public void Links_never_contain_the_email_address()
    {
        AccountEmails emails = Emails("https://app.ticketrush.test");

        foreach (EmailMessage message in new[]
        {
            emails.ConfirmEmail("ada@example.com", UserId, "tok"),
            emails.ResetPassword("ada@example.com", UserId, "tok"),
        })
        {
            message.TextBody.ShouldNotContain("ada@example.com");
        }
    }

    [Theory]
    [InlineData("https://app.ticketrush.test", true)]
    [InlineData("http://localhost:5173", true)]
    [InlineData("https://app.ticketrush.test/web/", true)]
    [InlineData("ftp://app.ticketrush.test", false)]
    [InlineData("https://app.ticketrush.test/?next=x", false)]
    [InlineData("https://app.ticketrush.test/#top", false)]
    public void IsValidBaseUrl_accepts_only_absolute_http_urls_without_query_or_fragment(string url, bool valid)
    {
        AccountLinkOptions.IsValidBaseUrl(new Uri(url)).ShouldBe(valid);
    }

    [Fact]
    public void IsValidBaseUrl_rejects_null_and_relative_urls()
    {
        AccountLinkOptions.IsValidBaseUrl(null).ShouldBeFalse();
        AccountLinkOptions.IsValidBaseUrl(new Uri("/relative", UriKind.Relative)).ShouldBeFalse();
    }

    private static AccountEmails Emails(string baseUrl) =>
        new(Options.Create(new AccountLinkOptions { AppBaseUrl = new Uri(baseUrl) }));
}
