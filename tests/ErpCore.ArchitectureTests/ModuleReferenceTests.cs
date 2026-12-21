using System.Text.RegularExpressions;
using ArchUnitNET.xUnitV3;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace ErpCore.ArchitectureTests;

/// <summary>Rule 1: a module references only SharedKernel, Contracts, Infrastructure and other modules' .Contracts projects.</summary>
public sealed partial class ModuleReferenceTests
{
    private static readonly string[] Kernel = ["ErpCore.SharedKernel", "ErpCore.Contracts", "ErpCore.Infrastructure"];

    [GeneratedRegex(@"^ErpCore\.Modules\.\w+\.Contracts$")]
    private static partial Regex ModuleContracts();

    [Fact]
    public void Module_assemblies_reference_only_the_kernel_and_module_contracts()
    {
        var violations = Solution.Modules
            .SelectMany(module => Solution.ErpCoreReferences(module.Implementation)
                .Where(name => !Kernel.Contains(name) && !ModuleContracts().IsMatch(name))
                .Select(name => $"{module.Name} references {name}"))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void Module_types_do_not_depend_on_other_modules_implementations()
    {
        foreach (var module in Solution.Modules)
        {
            var others = Solution.Modules.Where(m => m != module).Select(m => m.Implementation).ToArray();

            Types().That().ResideInAssembly(module.Implementation)
                .Should().NotDependOnAny(Types().That().ResideInAssembly(others[0], others[1..]))
                .Because($"{module.Name} may use other modules only through their .Contracts projects")
                .Check(Solution.Architecture);
        }
    }
}
