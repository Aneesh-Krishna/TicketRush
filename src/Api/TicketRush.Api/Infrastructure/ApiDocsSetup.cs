using Asp.Versioning;

using Scalar.AspNetCore;

namespace TicketRush.Api.Infrastructure;

internal static class ApiDocsSetup
{
    /// <summary>
    /// URL-segment versioning (/api/v1/...), with v1 as the only version so far. Each module declares its own
    /// version set (see MapModuleGroup), and the "api-supported-versions" response header tells clients what exists.
    /// OpenAPI is registered through the versioning builder (Asp.Versioning.OpenApi), which creates one document
    /// per API version, named by GroupNameFormat: today that is the single "v1" document. A plain AddOpenApi("v1")
    /// would be replaced by these services (analyzer AV0029), and would need updating by hand when v2 arrives.
    /// SubstituteApiVersionInUrl puts the real number in the paths: /api/v1/catalog/ping, not /api/v{version}/...
    /// </summary>
    public static IServiceCollection AddTicketRushApiVersioning(this IServiceCollection services)
    {
        services.AddApiVersioning(options =>
            {
                options.DefaultApiVersion = new ApiVersion(1);
                options.ApiVersionReader = new UrlSegmentApiVersionReader();
                options.ReportApiVersions = true;
            })
            .AddApiExplorer(options =>
            {
                options.GroupNameFormat = "'v'V"; // document name: "v1"
                options.SubstituteApiVersionInUrl = true;
            })
            .AddOpenApi(options =>
            {
                options.Document.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
                options.Document.AddOperationTransformer<BearerSecuritySchemeTransformer>();
                options.Document.AddOperationTransformer<MarketHeaderOperationTransformer>();
            });

        return services;
    }

    /// <summary>
    /// /openapi/v1.json and the Scalar UI at /scalar, in Development only: in production the API surface is
    /// not advertised, and Scalar's HTML would need its own CSP.
    /// </summary>
    public static WebApplication MapTicketRushApiDocs(this WebApplication app)
    {
        if (app.Environment.IsDevelopment())
        {
            // Public: Development only, and the docs must load before you have a token to paste into them.
            app.MapOpenApi().WithDocumentPerVersion()
                .AllowAnonymous();
            app.MapScalarApiReference(options => options
                    .WithTitle("TicketRush API")
                    .AddPreferredSecuritySchemes(BearerSecuritySchemeTransformer.SchemeName))
                .AllowAnonymous();
        }

        return app;
    }
}
