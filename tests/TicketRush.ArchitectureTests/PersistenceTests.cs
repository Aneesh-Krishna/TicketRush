using System.Reflection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata;

using TicketRush.BuildingBlocks.Markets;

namespace TicketRush.ArchitectureTests;

/// <summary>
/// Rules for EF Core: each module's data stays private to the module. DbContexts and entities are internal,
/// contracts don't expose EF Core, and no module touches another module's DbContext.
/// </summary>
public class PersistenceTests
{
    // Every module implementation assembly, plus BuildingBlocks (it holds the audit log's DbContext).
    public static TheoryData<string> AssembliesWithData() =>
        new(TicketRushAssemblies.ImplementationNames().Append(TicketRushAssemblies.BuildingBlocks.GetName().Name!));

    public static TheoryData<string> ImplementationAssemblies() => new(TicketRushAssemblies.ImplementationNames());

    public static TheoryData<string> ContractsAssemblies() => new(TicketRushAssemblies.ContractsNames());

    [Theory]
    [MemberData(nameof(ImplementationAssemblies))]
    public void Module_has_exactly_one_DbContext(string assemblyName)
    {
        Type[] dbContexts = DbContextTypes(TicketRushAssemblies.Get(assemblyName));

        Assert.True(dbContexts.Length == 1,
            $"{assemblyName} should have one DbContext (one schema per module), found: {Names(dbContexts)}");
    }

    [Theory]
    [MemberData(nameof(AssembliesWithData))]
    public void DbContexts_are_internal(string assemblyName)
    {
        Type[] publicContexts = DbContextTypes(TicketRushAssemblies.Get(assemblyName)).Where(IsVisibleOutside).ToArray();

        Assert.True(publicContexts.Length == 0,
            $"{assemblyName} exposes its DbContext: {Names(publicContexts)}. Make it internal; share data through .Contracts.");
    }

    [Theory]
    [MemberData(nameof(AssembliesWithData))]
    public void Every_DbContext_has_a_design_time_factory(string assemblyName)
    {
        Assembly assembly = TicketRushAssemblies.Get(assemblyName);
        HashSet<Type> withFactory = DesignTimeFactories(assembly).Select(f => f.ContextType).ToHashSet();

        Type[] missing = DbContextTypes(assembly).Where(c => !withFactory.Contains(c)).ToArray();

        Assert.True(missing.Length == 0,
            $"`dotnet ef migrations add` needs an IDesignTimeDbContextFactory for: {Names(missing)}");
    }

    [Theory]
    [MemberData(nameof(AssembliesWithData))]
    public void Entities_are_internal(string assemblyName)
    {
        // The model is what EF Core actually maps, so this catches every entity, owned type and join entity,
        // not just the ones exposed as DbSet properties. Building it opens no database connection.
        List<string> publicEntities = [];
        foreach ((Type contextType, Func<DbContext> create) in DesignTimeFactories(TicketRushAssemblies.Get(assemblyName)))
        {
            using DbContext dbContext = create();
            publicEntities.AddRange(dbContext.Model.GetEntityTypes()
                .Where(entity => !entity.HasSharedClrType) // property-bag entities use Dictionary<string, object>
                .Select(entity => entity.ClrType)
                .Where(IsOurs)
                .Where(IsVisibleOutside)
                .Select(type => $"{type.FullName} (in {contextType.Name})"));
        }

        Assert.True(publicEntities.Count == 0,
            $"{assemblyName} has public entities: {string.Join(", ", publicEntities)}. Make them internal.");
    }

    [Theory]
    [MemberData(nameof(AssembliesWithData))]
    public void Market_scoped_entities_have_the_market_query_filter(string assemblyName)
    {
        // Without the filter, an IMarketScoped entity would be readable from every market. The interceptor still
        // guards writes, so this is the read-side check: ApplyMarketQueryFilters(this) must be in OnModelCreating.
        List<string> unfiltered = [];
        foreach ((Type contextType, Func<DbContext> create) in DesignTimeFactories(TicketRushAssemblies.Get(assemblyName)))
        {
            using DbContext dbContext = create();
            unfiltered.AddRange(dbContext.Model.GetEntityTypes()
                .Where(entity => entity.BaseType is null && !entity.IsOwned())
                .Where(entity => entity.ClrType.IsAssignableTo(typeof(IMarketScoped)))
                .Where(entity => !HasMarketFilter(entity) || dbContext is not IMarketScopedDbContext)
                .Select(entity => $"{entity.ClrType.FullName} (in {contextType.Name})"));
        }

        Assert.True(unfiltered.Count == 0,
            $"{assemblyName} has market-scoped entities without the \"{MarketModelBuilderExtensions.FilterName}\" query filter: " +
            $"{string.Join(", ", unfiltered)}. Implement IMarketScopedDbContext and call modelBuilder.ApplyMarketQueryFilters(this) last in OnModelCreating.");
    }

    [Theory]
    [MemberData(nameof(ContractsAssemblies))]
    public void Contracts_do_not_reference_EF_Core(string assemblyName)
    {
        string[] offending = TicketRushAssemblies.Referenced(assemblyName)
            .Where(r => r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                     || r.StartsWith("Npgsql", StringComparison.Ordinal))
            .ToArray();

        Assert.True(offending.Length == 0,
            $"{assemblyName} is a public contract and must not expose persistence types, but references: {string.Join(", ", offending)}");
    }

    // The assembly-reference rule in ModuleBoundaryTests already makes this impossible (another module's
    // DbContext lives in its implementation assembly, which a module may not reference). Asserted on its own
    // so the failure names the actual problem if that rule is ever relaxed.
    [Theory]
    [MemberData(nameof(ImplementationAssemblies))]
    public void Modules_do_not_reference_another_modules_DbContext(string assemblyName)
    {
        HashSet<string> referenced = TicketRushAssemblies.Referenced(assemblyName).ToHashSet(StringComparer.Ordinal);

        string[] offending = TicketRushAssemblies.Modules
            .Where(module => module.GetName().Name != assemblyName)
            .SelectMany(DbContextTypes)
            .Where(context => referenced.Contains(context.Assembly.GetName().Name!))
            .Select(context => context.FullName!)
            .ToArray();

        Assert.True(offending.Length == 0,
            $"{assemblyName} can reach another module's DbContext: {string.Join(", ", offending)}. Use that module's .Contracts.");
    }

    private static bool HasMarketFilter(IEntityType entity) =>
        entity.GetDeclaredQueryFilters().Any(filter => filter.Key == MarketModelBuilderExtensions.FilterName);

    private static Type[] DbContextTypes(Assembly assembly) =>
        assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && t.IsAssignableTo(typeof(DbContext))).ToArray();

    // Every IDesignTimeDbContextFactory<T> in the assembly, as (T, a way to create T).
    private static IEnumerable<(Type ContextType, Func<DbContext> Create)> DesignTimeFactories(Assembly assembly) =>
        assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract)
            .SelectMany(factory => factory.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDesignTimeDbContextFactory<>))
                .Select(i => (i.GetGenericArguments()[0], (Func<DbContext>)(() => CreateWith(factory, i)))));

    private static DbContext CreateWith(Type factoryType, Type factoryInterface)
    {
        object factory = Activator.CreateInstance(factoryType, nonPublic: true)!;
        MethodInfo create = factoryInterface.GetMethod(nameof(IDesignTimeDbContextFactory<DbContext>.CreateDbContext))!;
        return (DbContext)create.Invoke(factory, [Array.Empty<string>()])!;
    }

    // Entity classes we wrote. ASP.NET Core Identity maps its own public classes (IdentityRole<Guid>,
    // IdentityUserClaim<Guid>, ...) in the Identity module; they can't be made internal, and exposing them reveals
    // nothing of ours: the DbContext that reads them is still internal. Our own entities (AppUser) are still checked.
    private static bool IsOurs(Type type) => type.Assembly.GetName().Name!.StartsWith("TicketRush.", StringComparison.Ordinal);

    // Public, or nested public inside a public type: visible to other assemblies.
    private static bool IsVisibleOutside(Type type) => type.IsVisible;

    private static string Names(IEnumerable<Type> types) => string.Join(", ", types.Select(t => t.FullName));
}
