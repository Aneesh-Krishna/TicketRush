using Microsoft.AspNetCore.Http.HttpResults;

using TicketRush.BuildingBlocks.Results;

namespace TicketRush.BuildingBlocks.Tests;

public sealed class ResultExtensionsTests
{
    [Theory]
    [InlineData(ErrorType.Validation, 400, "Bad Request")]
    [InlineData(ErrorType.NotFound, 404, "Not Found")]
    [InlineData(ErrorType.Conflict, 409, "Conflict")]
    [InlineData(ErrorType.Unauthorized, 401, "Unauthorized")]
    [InlineData(ErrorType.Forbidden, 403, "Forbidden")]
    [InlineData(ErrorType.PreconditionFailed, 412, "Precondition Failed")]
    public void ToProblem_maps_error_type_to_status_code_and_title(ErrorType type, int status, string title)
    {
        ProblemHttpResult problem = new Error("module.code", "Safe message.", type).ToProblem();

        problem.StatusCode.ShouldBe(status);
        problem.ProblemDetails.Status.ShouldBe(status);
        problem.ProblemDetails.Title.ShouldBe(title);
        problem.ProblemDetails.Type.ShouldStartWith("https://tools.ietf.org/html/rfc9110#");
        problem.ContentType.ShouldBe("application/problem+json");
    }

    [Fact]
    public void ToProblem_maps_too_many_requests_to_429_with_the_rfc_6585_type()
    {
        // 429 is defined in RFC 6585, not RFC 9110, so it has its own type link.
        ProblemHttpResult problem = Error.TooManyRequests("module.slow_down", "Wait a minute.").ToProblem();

        problem.StatusCode.ShouldBe(429);
        problem.ProblemDetails.Title.ShouldBe("Too Many Requests");
        problem.ProblemDetails.Type.ShouldBe("https://tools.ietf.org/html/rfc6585#section-4");
    }

    [Fact]
    public void ToProblem_maps_precondition_required_to_428_with_the_rfc_6585_type()
    {
        ProblemHttpResult problem = Error.PreconditionRequired("module.if_match_required", "Send If-Match.").ToProblem();

        problem.StatusCode.ShouldBe(428);
        problem.ProblemDetails.Title.ShouldBe("Precondition Required");
        problem.ProblemDetails.Type.ShouldBe("https://tools.ietf.org/html/rfc6585#section-3");
    }

    [Fact]
    public void ToProblem_puts_message_in_detail_and_code_in_extensions()
    {
        ProblemHttpResult problem = Error.Conflict("booking.seat_taken", "That seat is already held.").ToProblem();

        problem.ProblemDetails.Detail.ShouldBe("That seat is already held.");
        problem.ProblemDetails.Extensions[ResultExtensions.ErrorCodeKey].ShouldBe("booking.seat_taken");
    }

    [Fact]
    public void ToProblem_on_failed_result_uses_its_error()
    {
        Result result = Error.Forbidden("orders.not_owner", "You cannot view this order.");

        result.ToProblem().StatusCode.ShouldBe(403);
    }

    [Fact]
    public void ToProblem_on_successful_result_throws()
    {
        Should.Throw<InvalidOperationException>(() => Result.Success().ToProblem());
    }

    [Fact]
    public void StatusCodeFor_unknown_error_type_throws()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ResultExtensions.StatusCodeFor((ErrorType)999));
    }
}
