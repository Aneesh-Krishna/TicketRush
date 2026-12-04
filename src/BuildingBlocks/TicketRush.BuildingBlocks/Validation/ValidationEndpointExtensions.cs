using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace TicketRush.BuildingBlocks.Validation;

public static class ValidationEndpointExtensions
{
    /// <summary>
    /// Validates the <typeparamref name="TRequest"/> argument with its registered <c>IValidator</c> and returns
    /// 400 ValidationProblem when it fails. Also documents the 400 response in OpenAPI.
    /// </summary>
    public static RouteHandlerBuilder WithRequestValidation<TRequest>(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .AddEndpointFilter<ValidationFilter<TRequest>>()
            .ProducesValidationProblem();
    }
}
