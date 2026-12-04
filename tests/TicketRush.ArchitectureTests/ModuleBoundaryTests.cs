using System.Reflection;

namespace TicketRush.ArchitectureTests;

public class ModuleBoundaryTests
{
    private const string ModulePrefix = "TicketRush.Modules.";
    private const string ContractsSuffix = ".Contracts";

    // Every TicketRush.Modules.*.dll next to the test assembly. New modules are picked up
    // automatically, as long as this test project references the Api (which references every module).
    private static readonly Assembly[] ModuleAssemblies = Directory
        .GetFiles(AppContext.BaseDirectory, ModulePrefix + "*.dll")
        .Select(path => Assembly.LoadFrom(path))
        .ToArray();

    public static TheoryData<string> ImplementationAssemblies() =>
        new(ModuleAssemblies.Select(a => a.GetName().Name!).Where(n => !n.EndsWith(ContractsSuffix, StringComparison.Ordinal)));

    public static TheoryData<string> ContractsAssemblies() =>
        new(ModuleAssemblies.Select(a => a.GetName().Name!).Where(n => n.EndsWith(ContractsSuffix, StringComparison.Ordinal)));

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

    // Note: the compiler only records references that the code actually uses, so this
    // catches real boundary breaks (using a type), not an unused <ProjectReference>.
    private static IEnumerable<string> Referenced(string assemblyName) =>
        ModuleAssemblies.Single(a => a.GetName().Name == assemblyName)
            .GetReferencedAssemblies()
            .Select(r => r.Name!);
}
