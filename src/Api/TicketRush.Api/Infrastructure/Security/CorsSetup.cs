using Microsoft.Extensions.Options;

using TicketRush.BuildingBlocks.Correlation;
using TicketRush.BuildingBlocks.Markets;

using FrameworkCorsOptions = Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions;

namespace TicketRush.Api.Infrastructure.Security;

internal static class CorsSetup
{
    public const string PolicyName = "TicketRushCors";

    /// <summary>
    /// One named policy, built from <see cref="CorsOptions.AllowedOrigins"/>. A request from any other origin gets
    /// no Access-Control-* headers, so the browser refuses to hand the response to that page's script.
    /// No AllowCredentials: the API authenticates with a bearer token in the Authorization header, not cookies, so
    /// the browser has no ambient credentials to send. Methods and headers are listed, not "any": extend the
    /// lists when an endpoint needs more.
    /// </summary>
    public static IServiceCollection AddTicketRushCors(this IServiceCollection services)
    {
        services.AddOptions<CorsOptions>()
            .BindConfiguration(CorsOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<CorsOptions>, CorsOptionsValidator>();

        services.AddCors();
        services.AddOptions<FrameworkCorsOptions>()
            .Configure<IOptions<CorsOptions>>((cors, allowed) => cors.AddPolicy(PolicyName, policy => policy
                .WithOrigins([.. allowed.Value.AllowedOrigins])
                .WithMethods(HttpMethods.Get, HttpMethods.Post, HttpMethods.Put, HttpMethods.Patch, HttpMethods.Delete)
                .WithHeaders("Authorization", "Content-Type", "If-Match", CorrelationId.HeaderName, MarketResolutionOptions.HeaderName)
                .WithExposedHeaders(CorrelationId.HeaderName, "api-supported-versions", "Retry-After", "ETag", "Location")
                .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));

        return services;
    }
}
