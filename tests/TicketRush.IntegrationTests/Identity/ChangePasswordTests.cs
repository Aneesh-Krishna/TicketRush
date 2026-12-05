using System.Net;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

public sealed class ChangePasswordTests(PostgresFixture postgres) : IdentityTest(postgres)
{
    private const string Email = "margaret@example.com";

    [Fact]
    public async Task ChangePassword_sets_the_new_password_and_audits_it()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);

        (await StatusOf(ChangePasswordAsync(login.AccessToken, Password, NewPassword))).ShouldBe(HttpStatusCode.NoContent);

        (await StatusOf(LoginAsync(Email, Password))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusOf(LoginAsync(Email, NewPassword))).ShouldBe(HttpStatusCode.OK);
        (await AuditCountAsync("identity.password_change", AuditOutcome.Success, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task ChangePassword_revokes_every_session_and_changes_the_security_stamp()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        AuthTokens laptop = await LoginForTokensAsync(Email);
        AuthTokens phone = await LoginForTokensAsync(Email);
        string stampBefore = await SecurityStampAsync(userId);

        (await StatusOf(ChangePasswordAsync(laptop.AccessToken, Password, NewPassword))).ShouldBe(HttpStatusCode.NoContent);

        (await StatusOf(RefreshAsync(laptop.RefreshToken))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusOf(RefreshAsync(phone.RefreshToken))).ShouldBe(HttpStatusCode.Unauthorized);
        (await SecurityStampAsync(userId)).ShouldNotBe(stampBefore);
    }

    [Fact]
    public async Task ChangePassword_with_the_wrong_current_password_returns_400_and_keeps_the_sessions()
    {
        Guid userId = await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);

        using HttpResponseMessage response = await ChangePasswordAsync(login.AccessToken, "not my password at all", NewPassword);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("identity.invalid_current_password");
        (await StatusOf(RefreshAsync(login.RefreshToken))).ShouldBe(HttpStatusCode.OK);
        (await AuditCountAsync("identity.password_change", AuditOutcome.Failure, userId)).ShouldBe(1);
    }

    [Fact]
    public async Task ChangePassword_to_a_weak_password_returns_400()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);

        using HttpResponseMessage response = await ChangePasswordAsync(login.AccessToken, Password, "short");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("identity.weak_password");
        (await StatusOf(LoginAsync(Email, Password))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChangePassword_without_an_access_token_returns_401()
    {
        await RegisterConfirmedAsync(Email);

        (await StatusOf(ChangePasswordAsync(accessToken: null, Password, NewPassword))).ShouldBe(HttpStatusCode.Unauthorized);

        (await StatusOf(LoginAsync(Email, Password))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChangePassword_with_a_refresh_token_instead_of_an_access_token_returns_401()
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);

        (await StatusOf(ChangePasswordAsync(login.RefreshToken, Password, NewPassword))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("", NewPassword)]
    [InlineData(Password, "")]
    public async Task ChangePassword_invalid_input_returns_400(string currentPassword, string newPassword)
    {
        await RegisterConfirmedAsync(Email);
        AuthTokens login = await LoginForTokensAsync(Email);

        (await StatusOf(ChangePasswordAsync(login.AccessToken, currentPassword, newPassword))).ShouldBe(HttpStatusCode.BadRequest);
    }

    private Task<string> SecurityStampAsync(Guid userId) =>
        ScalarAsync<string>("SELECT security_stamp FROM identity.users WHERE id = @id", ("id", userId));
}
