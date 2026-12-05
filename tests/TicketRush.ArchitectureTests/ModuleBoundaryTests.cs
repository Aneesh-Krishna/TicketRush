namespace TicketRush.ArchitectureTests;

public class ModuleBoundaryTests
{
    private const string ModulePrefix = TicketRushAssemblies.ModulePrefix;
    private const string ContractsSuffix = TicketRushAssemblies.ContractsSuffix;

    public static TheoryData<string> ImplementationAssemblies() => new(TicketRushAssemblies.ImplementationNames());

    public static TheoryData<string> ContractsAssemblies() => new(TicketRushAssemblies.ContractsNames());

    [Fact]
    public void Module_assemblies_are_found()
    {
        Assert.NotEmpty(ImplementationAssemblies());
        Assert.NotEmpty(ContractsAssemblies());
    }

    [Theory]
    [MemberData(nameof(ImplementationAssemblies))]
    public void Modules_reference_only_the_contracts_of_other_modules(string assemblyName)
    {
        var offending = Referenced(assemblyName)
            .Where(r => r.StartsWith(ModulePrefix, StringComparison.Ordinal))
            .Where(r => !r.EndsWith(ContractsSuffix, StringComparison.Ordinal))
            .ToList();

        Assert.True(offending.Count == 0,
            $"{assemblyName} uses another module's internals: {string.Join(", ", offending)}. Reference its .Contracts project instead.");
    }

    [Theory]
    [MemberData(nameof(ContractsAssemblies))]
    public void Contracts_do_not_depend_on_AspNetCore_or_module_internals(string assemblyName)
    {
        var offending = Referenced(assemblyName)
            .Where(r => r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                     || (r.StartsWith(ModulePrefix, StringComparison.Ordinal) && !r.EndsWith(ContractsSuffix, StringComparison.Ordinal)))
            .ToList();

        Assert.True(offending.Count == 0,
            $"{assemblyName} must stay a plain contracts library, but references: {string.Join(", ", offending)}");
    }

    private static IEnumerable<string> Referenced(string assemblyName) => TicketRushAssemblies.Referenced(assemblyName);
}
