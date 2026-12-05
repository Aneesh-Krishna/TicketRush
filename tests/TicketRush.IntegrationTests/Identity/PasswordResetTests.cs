using System.Net;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

public sealed class PasswordResetTests(PostgresFixture postgres) : IdentityTest(postgres)
{
    private const string Email = "barbara@example.com";

    [Fact]
    public async Task ForgotPassword_for_a_confirmed_account_returns_202_emails_a_reset_link_and_audits_it()
    {
        Guid userId = await RegisterConfirmedAsync(Email);

        (await StatusOf(ForgotPasswordAsync(Email))).ShouldBe(HttpStatusCode.Accepted);

        LastEmailTo(Email).Subject.ShouldBe("Reset your TicketRush password");
        InMemoryEmailSender.LinkIn(LastEmailTo(Email)).GetLeftPart(UriPartial.Path)
            .ShouldBe($"{TicketRushApiFactory.AllowedOrigin}/reset-password");
        InMemoryEmailSender.TokenLinkIn(LastEmailTo(Email)).UserId.ShouldBe(userId);
        (await AuditCountAsync("identity.password_reset_requested", AuditOutcome.Success, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task ForgotPassword_for_an_unknown_email_returns_the_same_response_and_sends_nothing()
    {
        await RegisterConfirmedAsync(Email);
        int sent = Emails.Messages.Count;

        using HttpResponseMessage known = await ForgotPasswordAsync(Email);
        using HttpResponseMessage unknown = await ForgotPasswordAsync("ghost@example.com");

        unknown.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        unknown.StatusCode.ShouldBe(known.StatusCode);
        (await ComparableBodyAsync(unknown)).ShouldBe(await ComparableBodyAsync(known));
        Emails.Messages.Count.ShouldBe(sent + 1); // only the known account got an email
        (await AuditCountAsync("identity.password_reset_requested", AuditOutcome.Failure)).ShouldBe(1);
    }

    [Fact]
    public async Task ForgotPassword_for_an_unconfirmed_account_returns_202_and_sends_nothing()
    {
        await RegisterUnconfirmedAsync(Email);
        int sent = Emails.Messages.Count;

        (await StatusOf(ForgotPasswordAsync(Email))).ShouldBe(HttpStatusCode.Accepted);

        Emails.Messages.Count.ShouldBe(sent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public async Task ForgotPassword_invalid_email_returns_400(string email)
    {
        (await StatusOf(ForgotPasswordAsync(email))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ResetPassword_with_the_emailed_token_sets_the_new_password_and_audits_it()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        (Guid linkUserId, string token) = await RequestResetAsync();

        (await StatusOf(ResetPasswordAsync(linkUserId, token))).ShouldBe(HttpStatusCode.NoContent);

        (await StatusOf(LoginAsync(Email, Password))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusOf(LoginAsync(Email, NewPassword))).ShouldBe(HttpStatusCode.NoContent);
        (await AuditCountAsync("identity.password_reset", AuditOutcome.Success, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task ResetPassword_token_works_only_once()
    {
        await RegisterConfirmedAsync(Email);
        (Guid userId, string token) = await RequestResetAsync();
        (await StatusOf(ResetPasswordAsync(userId, token))).ShouldBe(HttpStatusCode.NoContent);

        using HttpResponseMessage reused = await ResetPasswordAsync(userId, token, "a third long passphrase");

        reused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(reused)).ShouldBe("identity.invalid_token");
        (await StatusOf(LoginAsync(Email, NewPassword))).ShouldBe(HttpStatusCode.NoContent);
        (await AuditCountAsync("identity.password_reset", AuditOutcome.Failure, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task ResetPassword_after_the_token_expired_returns_400()
    {
        await RegisterConfirmedAsync(Email);
        (Guid userId, string token) = await RequestResetAsync();

        Time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));

        using HttpResponseMessage response = await ResetPasswordAsync(userId, token);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_token");
        (await StatusOf(LoginAsync(Email, Password))).ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ResetPassword_just_before_the_token_expires_returns_204()
    {
        await RegisterConfirmedAsync(Email);
        (Guid userId, string token) = await RequestResetAsync();

        Time.Advance(TimeSpan.FromHours(1) - TimeSpan.FromSeconds(1));

        (await StatusOf(ResetPasswordAsync(userId, token))).ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ResetPassword_older_token_stops_working_once_a_newer_one_is_used()
    {
        await RegisterConfirmedAsync(Email);
        (Guid userId, string first) = await RequestResetAsync();
        (_, string second) = await RequestResetAsync();

        (await StatusOf(ResetPasswordAsync(userId, second))).ShouldBe(HttpStatusCode.NoContent);

        (await StatusOf(ResetPasswordAsync(userId, first, "a third long passphrase"))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ResetPassword_with_a_weak_password_returns_400_and_leaves_the_token_usable()
    {
        await RegisterConfirmedAsync(Email);
        (Guid userId, string token) = await RequestResetAsync();

        using HttpResponseMessage weak = await ResetPasswordAsync(userId, token, "short");

        weak.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(weak)).ShouldBe("identity.weak_password");
        (await StatusOf(ResetPasswordAsync(userId, token))).ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ResetPassword_for_an_unknown_user_returns_400()
    {
        await RegisterConfirmedAsync(Email);
        (_, string token) = await RequestResetAsync();

        using HttpResponseMessage response = await ResetPasswordAsync(Guid.CreateVersion7(), token);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_token");
    }

    [Theory]
    [InlineData("""{"userId":"00000000-0000-0000-0000-000000000000","token":"abc","newPassword":"a long enough passphrase"}""")]
    [InlineData("""{"userId":"0193b6f0-0000-7000-8000-000000000001","token":"","newPassword":"a long enough passphrase"}""")]
    [InlineData("""{"userId":"0193b6f0-0000-7000-8000-000000000001","token":"abc","newPassword":""}""")]
    [InlineData("{}")]
    public async Task ResetPassword_invalid_input_returns_400(string body)
    {
        (await StatusOf(PostAsync("reset-password", body))).ShouldBe(HttpStatusCode.BadRequest);
    }

    private async Task<(Guid UserId, string Token)> RequestResetAsync()
    {
        (await StatusOf(ForgotPasswordAsync(Email))).ShouldBe(HttpStatusCode.Accepted);
        return InMemoryEmailSender.TokenLinkIn(LastEmailTo(Email));
    }
}
