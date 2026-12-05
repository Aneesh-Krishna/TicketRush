using System.Net;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

public sealed class RegisterTests(PostgresFixture postgres) : IdentityTest(postgres)
{
    private const string Email = "ada@example.com";

    [Fact]
    public async Task Register_new_email_returns_202_and_emails_a_confirmation_link()
    {
        using HttpResponseMessage response = await RegisterAsync(Email);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        Emails.SentTo(Email).ShouldHaveSingleItem().Subject.ShouldBe("Confirm your TicketRush email");
        Uri link = InMemoryEmailSender.LinkIn(LastEmailTo(Email));
        link.GetLeftPart(UriPartial.Path).ShouldBe($"{TicketRushApiFactory.AllowedOrigin}/confirm-email");
        link.Query.ShouldNotContain("example.com"); // the email address never goes in a URL
    }

    [Fact]
    public async Task Register_new_email_creates_an_unconfirmed_customer()
    {
        (Guid userId, _) = await RegisterUnconfirmedAsync(Email);

        (await ScalarAsync<bool>("SELECT email_confirmed FROM identity.users WHERE id = @id", ("id", userId))).ShouldBeFalse();
        (await ScalarAsync<string>(
            "SELECT r.name FROM identity.user_roles ur JOIN identity.roles r ON r.id = ur.role_id WHERE ur.user_id = @id",
            ("id", userId))).ShouldBe("Customer");
        userId.Version.ShouldBe(7);
    }

    [Fact]
    public async Task Register_stores_a_password_hash_not_the_password()
    {
        (Guid userId, _) = await RegisterUnconfirmedAsync(Email);

        string hash = await ScalarAsync<string>("SELECT password_hash FROM identity.users WHERE id = @id", ("id", userId));
        hash.ShouldNotContain(Password);
    }

    [Fact]
    public async Task Register_duplicate_email_returns_the_same_response_as_a_new_email()
    {
        using HttpResponseMessage first = await RegisterAsync(Email);
        using HttpResponseMessage duplicate = await RegisterAsync(Email, "another long passphrase");

        duplicate.StatusCode.ShouldBe(first.StatusCode);
        (await ComparableBodyAsync(duplicate)).ShouldBe(await ComparableBodyAsync(first));
        duplicate.Content.Headers.ContentType.ShouldBe(first.Content.Headers.ContentType);
        (await ScalarAsync<long>("SELECT count(*) FROM identity.users")).ShouldBe(1);
    }

    [Fact]
    public async Task Register_duplicate_email_emails_the_owner_a_notice_without_a_token()
    {
        await RegisterUnconfirmedAsync(Email);

        (await StatusOf(RegisterAsync(Email))).ShouldBe(HttpStatusCode.Accepted);

        Emails.SentTo(Email).Count.ShouldBe(2);
        LastEmailTo(Email).Subject.ShouldBe("You already have a TicketRush account");
        InMemoryEmailSender.LinkIn(LastEmailTo(Email)).ToString().ShouldBe($"{TicketRushApiFactory.AllowedOrigin}/forgot-password");
    }

    [Fact]
    public async Task Register_duplicate_email_in_different_case_is_still_a_duplicate()
    {
        await RegisterUnconfirmedAsync(Email);

        (await StatusOf(RegisterAsync("ADA@Example.COM"))).ShouldBe(HttpStatusCode.Accepted);

        (await ScalarAsync<long>("SELECT count(*) FROM identity.users")).ShouldBe(1);
        Emails.SentTo(Email)[^1].Subject.ShouldBe("You already have a TicketRush account");
    }

    [Fact]
    public async Task Register_email_with_an_apostrophe_is_accepted()
    {
        // Identity's default user-name whitelist would reject this valid address.
        (await StatusOf(RegisterAsync("o'brien@example.com"))).ShouldBe(HttpStatusCode.Accepted);
    }

    [Theory]
    [InlineData("", Password, "Email")]
    [InlineData("not-an-email", Password, "Email")]
    [InlineData(Email, "", "Password")]
    public async Task Register_invalid_input_returns_400_validation_problem(string email, string password, string field)
    {
        using HttpResponseMessage response = await RegisterAsync(email, password);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain($"\"{field}\"");
        Emails.Messages.ShouldBeEmpty();
    }

    [Fact]
    public async Task Register_email_over_256_characters_returns_400()
    {
        string email = new string('a', 250) + "@example.com";

        (await StatusOf(RegisterAsync(email))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Register_password_over_128_characters_returns_400()
    {
        (await StatusOf(RegisterAsync(Email, new string('x', 64) + new string('y', 65)))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    public async Task Register_missing_or_malformed_body_returns_400(string body)
    {
        (await StatusOf(PostAsync("register", body))).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("short pass1")]   // 11 characters
    [InlineData("aaaaaaaaaaaaaa")] // long enough, but 1 unique character
    public async Task Register_weak_password_returns_400_and_creates_nothing(string password)
    {
        using HttpResponseMessage response = await RegisterAsync(Email, password);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("identity.weak_password");
        (await ScalarAsync<long>("SELECT count(*) FROM identity.users")).ShouldBe(0);
        Emails.Messages.ShouldBeEmpty();
    }

    [Fact]
    public async Task Register_weak_password_gets_the_same_400_whether_or_not_the_email_exists()
    {
        await RegisterUnconfirmedAsync(Email);

        using HttpResponseMessage existing = await RegisterAsync(Email, "short");
        using HttpResponseMessage fresh = await RegisterAsync("someone.else@example.com", "short");

        existing.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ComparableBodyAsync(existing)).ShouldBe(await ComparableBodyAsync(fresh));
    }
}
