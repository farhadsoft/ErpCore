using System.Reflection;
using System.Text.RegularExpressions;
using ArchUnitNET.xUnitV3;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace ErpCore.ArchitectureTests;

/// <summary>Rule 8: document numbers come only from the Numbering module, never from IDs.</summary>
public sealed partial class NumberingOwnsNumbersTests
{
    private const string NumberingContracts = "ErpCore.Modules.Numbering.Contracts";
    private const BindingFlags AllDeclared =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    [GeneratedRegex(@"^ErpCore\.Modules\.\w+\.Domain(\.|$)")]
    private static partial Regex DomainNamespace();

    [Fact]
    public void Nothing_outside_Numbering_depends_on_its_implementation()
    {
        var numbering = Solution.Modules.Single(m => m.Name == "Numbering");
        var others = new[] { Solution.SharedKernel, Solution.PluginContracts, Solution.Infrastructure }
            .Concat(Solution.Modules.Where(m => m != numbering).SelectMany(m => new[] { m.Implementation, m.Contracts }))
            .ToArray();

        Types().That().ResideInAssembly(others[0], others[1..])
            .Should().NotDependOnAny(Types().That().ResideInAssembly(numbering.Implementation))
            .Because("numbers are obtained through INumberSeriesService in Numbering.Contracts")
            .Check(Solution.Architecture);
    }

    [Fact]
    public void Document_numbers_are_strings()
    {
        var violations = DomainNumberProperties()
            .Where(x => x.Property.PropertyType != typeof(string))
            .Select(x => $"{x.Type.FullName}.Number is {x.Property.PropertyType.Name}; a document number is a formatted string such as FV/2026/0001")
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void Modules_with_numbered_documents_reference_the_numbering_contracts()
    {
        var violations = Solution.Modules
            .Where(module => module.Name != "Numbering")
            .Where(module => DomainNumberProperties().Any(x => x.Type.Assembly == module.Implementation))
            .Where(module => !Solution.ErpCoreReferences(module.Implementation).Contains(NumberingContracts))
            .Select(module => $"{module.Name} has a Number property but does not use {NumberingContracts}")
            .ToList();

        Assert.Empty(violations);
    }

    private static IEnumerable<(Type Type, PropertyInfo Property)> DomainNumberProperties() =>
        Solution.ModuleImplementations
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Namespace is not null && DomainNamespace().IsMatch(type.Namespace))
            .SelectMany(type => type.GetProperties(AllDeclared).Where(p => p.Name == "Number").Select(p => (type, p)));
}
