using TicketRush.BuildingBlocks.Results;

namespace TicketRush.BuildingBlocks.Tests;

public sealed class ResultTests
{
    private static readonly Error NotFound = Error.NotFound("catalog.event_not_found", "The event does not exist.");

    [Fact]
    public void Success_has_no_error()
    {
        Result result = Result.Success();

        result.IsSuccess.ShouldBeTrue();
        result.IsFailure.ShouldBeFalse();
        result.Error.ShouldBeNull();
    }

    [Fact]
    public void Failure_carries_the_error()
    {
        Result result = Result.Failure(NotFound);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(NotFound);
    }

    [Fact]
    public void Failure_with_null_error_throws()
    {
        Should.Throw<ArgumentNullException>(() => Result.Failure(null!));
        Should.Throw<ArgumentNullException>(() => Result.Failure<int>(null!));
    }

    [Fact]
    public void Error_converts_implicitly_to_failed_result()
    {
        Result result = NotFound;
        Result<string> typed = NotFound;

        result.Error.ShouldBe(NotFound);
        typed.Error.ShouldBe(NotFound);
    }

    [Fact]
    public void Value_converts_implicitly_to_successful_result()
    {
        Result<string> result = "hello";

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe("hello");
    }

    [Fact]
    public void Value_of_failed_result_throws_with_error_code()
    {
        Result<int> result = Result.Failure<int>(NotFound);

        InvalidOperationException error = Should.Throw<InvalidOperationException>(() => result.Value);

        error.Message.ShouldContain("catalog.event_not_found");
    }

    [Fact]
    public void Success_can_carry_null_value_for_nullable_types()
    {
        Result<string?> result = Result.Success<string?>(null);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeNull();
    }

    [Theory]
    [InlineData(ErrorType.Validation)]
    [InlineData(ErrorType.NotFound)]
    [InlineData(ErrorType.Conflict)]
    [InlineData(ErrorType.Unauthorized)]
    [InlineData(ErrorType.Forbidden)]
    public void Error_factories_set_the_type(ErrorType type)
    {
        Error error = type switch
        {
            ErrorType.Validation => Error.Validation("c", "m"),
            ErrorType.NotFound => Error.NotFound("c", "m"),
            ErrorType.Conflict => Error.Conflict("c", "m"),
            ErrorType.Unauthorized => Error.Unauthorized("c", "m"),
            _ => Error.Forbidden("c", "m"),
        };

        error.ShouldBe(new Error("c", "m", type));
    }
}
