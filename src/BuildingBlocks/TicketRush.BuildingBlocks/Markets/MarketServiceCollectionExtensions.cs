using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.FeatureManagement;

namespace TicketRush.BuildingBlocks.Markets;

public static class MarketServiceCollectionExtensions
{
    /// <summary>
    /// Everything markets need in the Api: the market list (<see cref="MarketRegistry"/>), the scoped
    /// <see cref="IMarketContext"/>, each market's <see cref="MarketOptions"/> (named, validated at startup), the
    /// resolution settings, and feature management with the <see cref="MarketFeatureFilter"/>.
    /// Add <c>app.UseMarketResolution()</c> to the pipeline as well.
    /// </summary>
    /// <remarks>
    /// Reads the market list from <paramref name="configuration"/> now, at registration, because each market needs its
    /// own named options registration. That is why a new market needs a restart.
    /// </remarks>
    public static IServiceCollection AddMarkets(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        MarketRegistry registry = MarketRegistry.FromConfiguration(configuration);
        services.AddSingleton(registry);
        services.AddMarketContext();

        services.AddSingleton<IValidateOptions<MarketOptions>, MarketOptionsValidator>();
        foreach (string code in registry.Codes)
        {
            services.AddOptions<MarketOptions>(code)
                .BindConfiguration($"{MarketOptions.SectionName}:{code}")
                .ValidateOnStart();
        }

        services.AddSingleton<IValidateOptions<MarketResolutionOptions>, MarketResolutionOptionsValidator>();
        services.AddOptions<MarketResolutionOptions>()
            .BindConfiguration(MarketResolutionOptions.SectionName)
            .ValidateOnStart();

        // Scoped, not singleton, feature management: the market filter depends on the request's IMarketContext.
        // Flags are declared in the "FeatureManagement" section; their per-market values live under Markets:{code}:Features.
        services.AddScopedFeatureManagement()
            .AddFeatureFilter<MarketFeatureFilter>();

        return services;
    }

    /// <summary>
    /// Only the scoped <see cref="MarketContext"/> / <see cref="IMarketContext"/> pair. Every host with a module
    /// DbContext gets it (AddModuleDbContext calls this), so the migrator, which has no markets, still builds the
    /// contexts: they run with no market.
    /// </summary>
    public static IServiceCollection AddMarketContext(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<MarketContext>();
        services.TryAddScoped<IMarketContext>(provider => provider.GetRequiredService<MarketContext>());
        return services;
    }
}
