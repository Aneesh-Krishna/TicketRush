using System.Text.Json.Nodes;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.Api.Infrastructure;

/// <summary>
/// Documents the X-Market header on every operation, as a list of the configured markets, so the OpenAPI document
/// tells clients about it and Scalar sends it (without it, every "try it" request would get 400 "Market required").
/// Required: the API docs run on localhost, which the host map doesn't cover.
/// </summary>
internal sealed class MarketHeaderOperationTransformer(MarketRegistry markets) : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = MarketResolutionOptions.HeaderName,
            In = ParameterLocation.Header,
            Required = true,
            Description = "The market (tenant) the request runs in.",
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = [.. markets.Codes.Select(code => (JsonNode)JsonValue.Create(code))],
            },
        });

        return Task.CompletedTask;
    }
}
