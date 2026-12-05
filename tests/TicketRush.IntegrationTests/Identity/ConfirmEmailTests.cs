using System.Net;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

public sealed class ConfirmEmailTests(PostgresFixture postgres) : IdentityTest(postgres)
{
    private const string Email = "grace@example.com";

    [Fact]
    public async Task ConfirmEmail_with_the_emailed_token_returns_204_and_confirms_the_email()
    {
        (Guid userId, string token) = await RegisterUnconfirmedAsync(Email);

        (await StatusOf(ConfirmEmailAsync(userId, token))).ShouldBe(HttpStatusCode.NoContent);

        (await ScalarAsync<bool>("SELECT email_confirmed FROM identity.users WHERE id = @id", ("id", userId))).ShouldBeTrue();
    }

    [Fact]
    public async Task ConfirmEmail_with_a_tampered_token_returns_400()
    {
        (Guid userId, string token) = await RegisterUnconfirmedAsync(Email);
        string tampered = (token[0] == 'A' ? 'B' : 'A') + token[1..];

        using HttpResponseMessage response = await ConfirmEmailAsync(userId, tampered);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_token");
    }

    [Fact]
    public async Task ConfirmEmail_with_a_token_that_is_not_base64url_returns_400()
    {
        (Guid userId, _) = await RegisterUnconfirmedAsync(Email);

        using HttpResponseMessage response = await ConfirmEmailAsync(userId, "not base64url!");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_token");
    }

    [Fact]
    public async Task ConfirmEmail_for_an_unknown_user_returns_the_same_400_as_a_bad_token()
    {
        (Guid userId, string token) = await RegisterUnconfirmedAsync(Email);

        using HttpResponseMessage unknownUser = await ConfirmEmailAsync(Guid.CreateVersion7(), token);
        using HttpResponseMessage badToken = await ConfirmEmailAsync(userId, "AAAA");

        unknownUser.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ComparableBodyAsync(unknownUser)).ShouldBe(await ComparableBodyAsync(badToken));
    }

    [Fact]
    public async Task ConfirmEmail_with_another_users_token_returns_400()
    {
        (Guid otherUser, _) = await RegisterUnconfirmedAsync("other@example.com");
        (_, string token) = await RegisterUnconfirmedAsync(Email);

        (await StatusOf(ConfirmEmailAsync(otherUser, token))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ConfirmEmail_after_the_token_expired_returns_400()
    {
        (Guid userId, string token) = await RegisterUnconfirmedAsync(Email);

        Time.Advance(TimeSpan.FromHours(24) + TimeSpan.FromSeconds(1));

        (await StatusOf(ConfirmEmailAsync(userId, token))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ConfirmEmail_just_before_the_token_expires_returns_204()
    {
        (Guid userId, string token) = await RegisterUnconfirmedAsync(Email);

        Time.Advance(TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1));

        (await StatusOf(ConfirmEmailAsync(userId, token))).ShouldBe(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("""{"userId":"00000000-0000-0000-0000-000000000000","token":"abc"}""")]
    [InlineData("""{"userId":"0193b6f0-0000-7000-8000-000000000001","token":""}""")]
    [InlineData("""{"userId":"not-a-guid","token":"abc"}""")]
    [InlineData("{}")]
    public async Task ConfirmEmail_invalid_input_returns_400(string body)
    {
        (await StatusOf(PostAsync("confirm-email", body))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ConfirmEmail_token_over_2048_characters_returns_400()
    {
        (await StatusOf(ConfirmEmailAsync(Guid.CreateVersion7(), new string('A', 2049)))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ResendConfirmation_for_an_unconfirmed_account_sends_a_new_link_that_works()
    {
        (Guid userId, _) = await RegisterUnconfirmedAsync(Email);

        (await StatusOf(ResendConfirmationAsync(Email))).ShouldBe(HttpStatusCode.Accepted);

        Emails.SentTo(Email).Count.ShouldBe(2);
        (Guid linkUserId, string token) = InMemoryEmailSender.TokenLinkIn(LastEmailTo(Email));
        linkUserId.ShouldBe(userId);
        (await StatusOf(ConfirmEmailAsync(userId, token))).ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ResendConfirmation_for_an_unknown_email_returns_202_and_sends_nothing()
    {
        (await StatusOf(ResendConfirmationAsync(Email))).ShouldBe(HttpStatusCode.Accepted);

        Emails.Messages.ShouldBeEmpty();
    }

    [Fact]
    public async Task ResendConfirmation_for_a_confirmed_account_returns_202_and_sends_nothing()
    {
        await RegisterConfirmedAsync(Email);
        int sent = Emails.Messages.Count;

        (await StatusOf(ResendConfirmationAsync(Email))).ShouldBe(HttpStatusCode.Accepted);

        Emails.Messages.Count.ShouldBe(sent);
    }

    [Fact]
    public async Task ResendConfirmation_invalid_email_returns_400()
    {
        (await StatusOf(ResendConfirmationAsync("nope"))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Confirmation_token_cannot_be_used_to_reset_the_password()
    {
        (Guid userId, string token) = await RegisterUnconfirmedAsync(Email);

        (await StatusOf(ResetPasswordAsync(userId, token))).ShouldBe(HttpStatusCode.BadRequest);
    }
}
