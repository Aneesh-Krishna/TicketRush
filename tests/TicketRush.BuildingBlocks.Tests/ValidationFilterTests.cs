using FluentValidation;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

using TicketRush.BuildingBlocks.Validation;

namespace TicketRush.BuildingBlocks.Tests;

public sealed class ValidationFilterTests
{
    private readonly ValidationFilter<CreateVenue> _filter = new(new CreateVenueValidator());
    private bool _handlerCalled;

    [Fact]
    public async Task Valid_request_reaches_the_handler()
    {
        object? result = await InvokeAsync(new CreateVenue("Royal Albert Hall", 5272));

        _handlerCalled.ShouldBeTrue();
        result.ShouldBe("handler result");
    }

    [Fact]
    public async Task Invalid_request_returns_400_validation_problem_with_every_failed_field()
    {
        object? result = await InvokeAsync(new CreateVenue("", 0));

        _handlerCalled.ShouldBeFalse();
        ValidationProblem problem = result.ShouldBeOfType<ValidationProblem>();
        problem.StatusCode.ShouldBe(400);
        problem.ProblemDetails.Errors.Keys.ShouldBe(["Name", "Capacity"], ignoreOrder: true);
    }

    [Fact]
    public async Task Missing_request_returns_400_validation_problem()
    {
        object? result = await InvokeAsync(null);

        _handlerCalled.ShouldBeFalse();
        ValidationProblem problem = result.ShouldBeOfType<ValidationProblem>();
        problem.ProblemDetails.Errors.Keys.ShouldBe([ValidationFilter<CreateVenue>.MissingRequestKey]);
    }

    [Fact]
    public async Task Request_is_found_among_other_arguments()
    {
        DefaultHttpContext http = new();
        DefaultEndpointFilterInvocationContext context = new(http, 42, "route value", new CreateVenue("", 1));

        object? result = await _filter.InvokeAsync(context, Handler);

        result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors.Keys.ShouldBe(["Name"]);
    }

    private async Task<object?> InvokeAsync(CreateVenue? request)
    {
        DefaultEndpointFilterInvocationContext context = new(new DefaultHttpContext(), request);
        return await _filter.InvokeAsync(context, Handler);
    }

    private ValueTask<object?> Handler(EndpointFilterInvocationContext _)
    {
        _handlerCalled = true;
        return ValueTask.FromResult<object?>("handler result");
    }

    public sealed record CreateVenue(string Name, int Capacity);

    private sealed class CreateVenueValidator : AbstractValidator<CreateVenue>
    {
        public CreateVenueValidator()
        {
            RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
            RuleFor(x => x.Capacity).InclusiveBetween(1, 200_000);
        }
    }
}
