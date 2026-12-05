using FluentValidation.Results;

using TicketRush.Modules.Identity.Features.ConfirmEmail;
using TicketRush.Modules.Identity.Features.ForgotPassword;
using TicketRush.Modules.Identity.Features.Login;
using TicketRush.Modules.Identity.Features.Register;
using TicketRush.Modules.Identity.Features.ResendConfirmation;
using TicketRush.Modules.Identity.Features.ResetPassword;

namespace TicketRush.Modules.Identity.Tests;

// Shape and size at the boundary. Password strength is Identity's job (integration tests).
public sealed class RequestValidatorTests
{
    private const string Email = "ada@example.com";
    private const string Password = "correct horse battery staple";
    private static readonly Guid UserId = Guid.CreateVersion7();

    public static TheoryData<string, string, string> InvalidCredentials() => new()
    {
        { "", Password, "Email" },
        { "not-an-email", Password, "Email" },
        { new string('a', 245) + "@example.com", Password, "Email" }, // 257 characters
        { Email, "", "Password" },
        { Email, new string('x', 129), "Password" },
    };

    [Fact]
    public void Register_valid_request_passes()
    {
        new RegisterRequestValidator().Validate(new RegisterRequest(Email, Password)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(InvalidCredentials))]
    public void Register_invalid_request_fails_on_the_right_field(string email, string password, string field)
    {
        ValidationResult result = new RegisterRequestValidator().Validate(new RegisterRequest(email, password));

        result.Errors.ShouldContain(error => error.PropertyName == field);
    }

    [Fact]
    public void Register_null_fields_fail_instead_of_throwing()
    {
        // System.Text.Json leaves a missing property null even though the record says string.
        ValidationResult result = new RegisterRequestValidator().Validate(new RegisterRequest(null!, null!));

        result.Errors.Select(error => error.PropertyName).Distinct().ShouldBe(["Email", "Password"], ignoreOrder: true);
    }

    [Fact]
    public void Login_valid_request_passes()
    {
        new LoginRequestValidator().Validate(new LoginRequest(Email, Password)).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Login_does_not_apply_the_password_strength_rules()
    {
        // An old password that predates a rule change must still be checkable.
        new LoginRequestValidator().Validate(new LoginRequest(Email, "short")).IsValid.ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(InvalidCredentials))]
    public void Login_invalid_request_fails_on_the_right_field(string email, string password, string field)
    {
        ValidationResult result = new LoginRequestValidator().Validate(new LoginRequest(email, password));

        result.Errors.ShouldContain(error => error.PropertyName == field);
    }

    [Theory]
    [InlineData(Email, true)]
    [InlineData("", false)]
    [InlineData("nope", false)]
    public void Email_only_requests_validate_the_email(string email, bool valid)
    {
        new ForgotPasswordRequestValidator().Validate(new ForgotPasswordRequest(email)).IsValid.ShouldBe(valid);
        new ResendConfirmationRequestValidator().Validate(new ResendConfirmationRequest(email)).IsValid.ShouldBe(valid);
    }

    [Fact]
    public void ConfirmEmail_valid_request_passes()
    {
        new ConfirmEmailRequestValidator().Validate(new ConfirmEmailRequest(UserId, "token")).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void ConfirmEmail_empty_user_id_and_token_fail()
    {
        ValidationResult result = new ConfirmEmailRequestValidator().Validate(new ConfirmEmailRequest(Guid.Empty, ""));

        result.Errors.Select(error => error.PropertyName).ShouldBe(["UserId", "Token"], ignoreOrder: true);
    }

    [Fact]
    public void ConfirmEmail_token_over_2048_characters_fails()
    {
        new ConfirmEmailRequestValidator().Validate(new ConfirmEmailRequest(UserId, new string('A', 2049))).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void ResetPassword_valid_request_passes()
    {
        new ResetPasswordRequestValidator().Validate(new ResetPasswordRequest(UserId, "token", Password)).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void ResetPassword_invalid_request_fails_on_every_field()
    {
        ValidationResult result = new ResetPasswordRequestValidator().Validate(new ResetPasswordRequest(Guid.Empty, "", new string('x', 129)));

        result.Errors.Select(error => error.PropertyName).Distinct().ShouldBe(["UserId", "Token", "NewPassword"], ignoreOrder: true);
    }
}
