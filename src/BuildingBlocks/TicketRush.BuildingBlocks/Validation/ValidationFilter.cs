using FluentValidation;

using Microsoft.AspNetCore.Http;

namespace TicketRush.BuildingBlocks.Validation;

/// <summary>
/// Runs the FluentValidation validator for <typeparamref name="TRequest"/> before the endpoint handler.
/// Invalid input never reaches the handler: the caller gets a 400 ValidationProblem listing every failed field.
/// Attach it with <see cref="ValidationEndpointExtensions.WithRequestValidation{TRequest}"/>.
/// </summary>
public sealed class ValidationFilter<TRequest>(IValidator<TRequest> validator) : IEndpointFilter
{
    /// <summary>The errors key used when the request has no body to validate.</summary>
    public const string MissingRequestKey = "request";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        TRequest? request = context.Arguments.OfType<TRequest>().FirstOrDefault();
        if (request is null)
        {
            // A nullable body parameter that was sent empty. Reject it rather than let the handler guess.
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [MissingRequestKey] = ["A request body is required."],
            });
        }

        FluentValidation.Results.ValidationResult result =
            await validator.ValidateAsync(request, context.HttpContext.RequestAborted);

        if (!result.IsValid)
        {
            return TypedResults.ValidationProblem(result.ToDictionary());
        }

        return await next(context);
    }
}
