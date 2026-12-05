using System.Reflection;

using TicketRush.BuildingBlocks;

namespace TicketRush.ArchitectureTests;

/// <summary>The assemblies the architecture rules look at.</summary>
internal static class TicketRushAssemblies
{
    public const string ModulePrefix = "TicketRush.Modules.";
    public const string ContractsSuffix = ".Contracts";

    // Every TicketRush.Modules.*.dll next to the test assembly. New modules are picked up
    // automatically, as long as this test project references the Api (which references every module).
    public static readonly Assembly[] Modules = Directory
        .GetFiles(AppContext.BaseDirectory, ModulePrefix + "*.dll")
        .Select(path => Assembly.LoadFrom(path))
        .ToArray();

    public static Assembly BuildingBlocks => typeof(BuildingBlocksAssembly).Assembly;

    public static bool IsContracts(Assembly assembly) =>
        assembly.GetName().Name!.EndsWith(ContractsSuffix, StringComparison.Ordinal);

    public static IEnumerable<string> ImplementationNames() =>
        Modules.Where(a => !IsContracts(a)).Select(a => a.GetName().Name!);

    public static IEnumerable<string> ContractsNames() =>
        Modules.Where(IsContracts).Select(a => a.GetName().Name!);

    /// <summary>A module assembly, or BuildingBlocks, by name.</summary>
    public static Assembly Get(string assemblyName) =>
        Modules.Append(BuildingBlocks).Single(a => a.GetName().Name == assemblyName);

    // Note: the compiler only records references that the code actually uses, so rules built on this
    // catch real boundary breaks (using a type), not an unused <ProjectReference>.
    public static IEnumerable<string> Referenced(string assemblyName) =>
        Get(assemblyName).GetReferencedAssemblies().Select(r => r.Name!);
}
