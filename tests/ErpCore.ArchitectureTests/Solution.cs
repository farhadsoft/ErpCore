using System.Reflection;
using System.Text.RegularExpressions;
using ArchUnitNET.Loader;
using ErpCore.Contracts.V1;
using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Architecture = ArchUnitNET.Domain.Architecture;
using Assembly = System.Reflection.Assembly;

namespace ErpCore.ArchitectureTests;

/// <summary>One module: its implementation assembly and its public <c>.Contracts</c> assembly.</summary>
internal sealed record ModuleAssemblies(string Name, Assembly Implementation, Assembly Contracts)
{
    public string Schema => Name.ToLowerInvariant();
}

/// <summary>The assemblies under test. Modules are discovered from the test output directory, so a new module is covered as soon as the test project references it.</summary>
internal static partial class Solution
{
    public static Assembly SharedKernel { get; } = typeof(TenantId).Assembly;

    public static Assembly PluginContracts { get; } = typeof(ContractsVersion).Assembly;

    public static Assembly Infrastructure { get; } = typeof(ModuleDbContext).Assembly;

    public static IReadOnlyList<ModuleAssemblies> Modules { get; } = DiscoverModules();

    public static Architecture Architecture { get; } = new ArchLoader()
        .LoadAssemblies([SharedKernel, PluginContracts, Infrastructure, .. Modules.SelectMany(m => new[] { m.Implementation, m.Contracts })])
        .Build();

    public static IEnumerable<Assembly> ModuleImplementations => Modules.Select(m => m.Implementation);

    public static IEnumerable<string> ErpCoreReferences(Assembly assembly) =>
        assembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(n => n.StartsWith("ErpCore.", StringComparison.Ordinal));

    [GeneratedRegex(@"^ErpCore\.Modules\.(?<name>\w+)$")]
    private static partial Regex ImplementationName();

    private static List<ModuleAssemblies> DiscoverModules() =>
        Directory.GetFiles(AppContext.BaseDirectory, "ErpCore.Modules.*.dll")
            .Select(Path.GetFileNameWithoutExtension)
            .Select(file => ImplementationName().Match(file!))
            .Where(match => match.Success)
            .Select(match => match.Groups["name"].Value)
            .Order()
            .Select(name => new ModuleAssemblies(
                name,
                Assembly.Load($"ErpCore.Modules.{name}"),
                Assembly.Load($"ErpCore.Modules.{name}.Contracts")))
            .ToList();
}
