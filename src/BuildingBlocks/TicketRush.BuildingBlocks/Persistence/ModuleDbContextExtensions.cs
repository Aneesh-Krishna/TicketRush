using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.BuildingBlocks.Persistence;

/// <summary>
/// The one way a module registers its DbContext, so every module maps to Postgres the same way:
/// its own schema, its own migrations history table in that schema, snake_case names, and the
/// <see cref="NpgsqlDataSource"/> the host registered (Aspire's, with its pooling, health check and tracing).
/// </summary>
public static class ModuleDbContextExtensions
{
    /// <summary>EF Core's default name. Each module keeps its own copy inside its own schema.</summary>
    public const string MigrationsHistoryTable = "__EFMigrationsHistory";

    // Used only by `dotnet ef migrations add`, which builds the model but never opens a connection.
    // No password on purpose: migrations are applied by TicketRush.MigrationService, never from a dev machine.
    private const string DesignTimeConnectionString = "Host=localhost;Database=ticketrush;Username=ticketrush_migrator";

    /// <summary>
    /// Registers <typeparamref name="TContext"/> (scoped) on the host's <see cref="NpgsqlDataSource"/>, and an
    /// <see cref="IModuleDatabase"/> so the migrator finds and migrates it without knowing the (internal) type.
    /// </summary>
    /// <remarks>
    /// Which database role the context runs as is decided by the host's connection string, not here: the Api
    /// connects as <c>ticketrush_app</c> (data only), TicketRush.MigrationService as <c>ticketrush_migrator</c> (DDL).
    /// </remarks>
    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services, string schema)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        services.AddSlowCommandLogging();

        // Every module context can depend on IMarketContext (even in the migrator, which sets no market), and every
        // one gets the interceptor that stamps and guards MarketId on IMarketScoped entities. It does nothing for a
        // context without such entities.
        services.AddMarketContext();
        services.TryAddSingleton<MarketSaveChangesInterceptor>();

        // EnableSensitiveDataLogging stays off on purpose: with it, EF Core's logs (and exceptions) would contain
        // parameter values, which can be emails, names or tokens.
        services.AddDbContext<TContext>((serviceProvider, options) => options
            .UseModuleNpgsql(serviceProvider.GetRequiredService<NpgsqlDataSource>(), schema)
            .AddInterceptors(
                serviceProvider.GetRequiredService<SlowCommandInterceptor>(),
                serviceProvider.GetRequiredService<MarketSaveChangesInterceptor>()));

        services.AddSingleton<IModuleDatabase>(new ModuleDatabase<TContext>(schema));
        return services;
    }

    // Once per host, however many modules register a DbContext: the Database settings (validated at startup)
    // and the one SlowCommandInterceptor every module's DbContext shares.
    private static void AddSlowCommandLogging(this IServiceCollection services)
    {
        if (services.Any(service => service.ServiceType == typeof(SlowCommandInterceptor)))
        {
            return;
        }

        services.AddOptions<DatabaseOptions>()
            .BindConfiguration(DatabaseOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<SlowCommandInterceptor>();
    }

    /// <summary>Npgsql + snake_case + a migrations history table inside <paramref name="schema"/>.</summary>
    public static DbContextOptionsBuilder UseModuleNpgsql(this DbContextOptionsBuilder options, NpgsqlDataSource dataSource, string schema)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        return options
            .UseNpgsql(dataSource, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema))
            .UseSnakeCaseNamingConvention();
    }

    /// <summary>
    /// Options for a module's <c>IDesignTimeDbContextFactory</c>: the same mapping as at runtime, so the
    /// migrations `dotnet ef` generates match what the app expects.
    /// </summary>
    public static DbContextOptions<TContext> CreateDesignTimeOptions<TContext>(string schema)
        where TContext : DbContext
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        return new DbContextOptionsBuilder<TContext>()
            .UseNpgsql(DesignTimeConnectionString, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema))
            .UseSnakeCaseNamingConvention()
            .Options;
    }
}
