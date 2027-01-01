using System.Reflection;
using System.Text.RegularExpressions;
using ArchUnitNET.xUnitV3;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace ErpCore.ArchitectureTests;

/// <summary>Rule 5: no <c>double</c> or <c>float</c> in Domain code; money is decimal plus currency (<c>ErpCore.SharedKernel.Money</c>).</summary>
public sealed partial class NoFloatingPointInDomainTests
{
    private const BindingFlags AllDeclared =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>
    /// The only types outside Domain that may use binary floating point, each with what it is for. None of them computes money,
    /// a price or a quantity that is stored. A new entry says why, and an entry that no longer needs to be here is removed.
    /// </summary>
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["ErpCore.Infrastructure.Export.XlsxMoney"] = "an Excel number cell is a double; the decimal is rounded first",
        ["ErpCore.Infrastructure.Export.XlsxRowWriter"] = "writes XlsxMoney's Excel number into the cell",
        ["ErpCore.Infrastructure.Import.XlsxReader"] = "reads the double an Excel cell holds",
        ["ErpCore.Infrastructure.Import.ImportTemplateWriter"] = "column width",
        ["ErpCore.Infrastructure.Logging.RequestLogEntry"] = "elapsed milliseconds",
        ["ErpCore.Modules.Inventory.Infrastructure.StockBalancesCheck"] = "elapsed seconds in the log",
        ["ErpCore.Modules.Ledger.Infrastructure.JournalTotalsCheck"] = "elapsed seconds in the log",
        ["ErpCore.Modules.Reporting.Infrastructure.StockBooksCheck"] = "elapsed seconds in the log",
        ["ErpCore.Modules.Sales.Infrastructure.Pdf.InvoicePdfRenderer"] = "page layout",
        ["ErpCore.Modules.Sales.Infrastructure.Pdf.PaperText"] = "text measuring for the page layout",
    };

    [GeneratedRegex(@"^ErpCore\.Modules\.\w+\.Domain(\.|$)")]
    private static partial Regex DomainNamespace();

    [Fact]
    public void Domain_types_do_not_depend_on_double_or_float()
    {
        Types().That().ResideInNamespaceMatching(@"^ErpCore\.Modules\.\w+\.Domain")
            .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(@"^System\.(Double|Single)$")
            .Because("money is ErpCore.SharedKernel.Money and quantities are decimal")
            .Check(Solution.Architecture);
    }

    // ArchUnitNET does not see every primitive use, so the members are scanned by reflection as well.
    [Fact]
    public void Domain_members_do_not_use_double_or_float()
    {
        var violations = Solution.ModuleImplementations
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Namespace is not null && DomainNamespace().IsMatch(type.Namespace))
            .SelectMany(FloatingPointUses)
            .ToList();

        Assert.Empty(violations);
    }

    // Endpoints, Application, Infrastructure, the contracts and the kernel carry amounts and quantities too.
    [Fact]
    public void Code_outside_the_domain_uses_double_or_float_only_where_named()
    {
        var users = new[] { Solution.SharedKernel, Solution.PluginContracts, Solution.Infrastructure }
            .Concat(Solution.Modules.SelectMany(module => new[] { module.Implementation, module.Contracts }))
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Namespace?.StartsWith("ErpCore.", StringComparison.Ordinal) == true)
            .SelectMany(type => FloatingPointUses(type).Select(use => (Owner: Outermost(type).FullName!, Use: use)))
            .ToList();

        Assert.Empty(users.Where(user => !Allowed.ContainsKey(user.Owner)).Select(user => user.Use));
        Assert.Empty(Allowed.Keys.Except(users.Select(user => user.Owner)));
    }

    // A lambda, an iterator or a nested class belongs to the type it is written in.
    private static Type Outermost(Type type) => type.DeclaringType is { } outer ? Outermost(outer) : type;

    private static IEnumerable<string> FloatingPointUses(Type type)
    {
        foreach (var field in type.GetFields(AllDeclared).Where(f => IsFloatingPoint(f.FieldType)))
        {
            yield return $"{type.FullName}.{field.Name}: field of type {field.FieldType.Name}";
        }

        foreach (var property in type.GetProperties(AllDeclared).Where(p => IsFloatingPoint(p.PropertyType)))
        {
            yield return $"{type.FullName}.{property.Name}: property of type {property.PropertyType.Name}";
        }

        foreach (var method in type.GetMethods(AllDeclared).Cast<MethodBase>().Concat(type.GetConstructors(AllDeclared)))
        {
            if (method is MethodInfo { ReturnType: var returnType } && IsFloatingPoint(returnType))
            {
                yield return $"{type.FullName}.{method.Name}: returns {returnType.Name}";
            }

            foreach (var parameter in method.GetParameters().Where(p => IsFloatingPoint(p.ParameterType)))
            {
                yield return $"{type.FullName}.{method.Name}: parameter '{parameter.Name}' of type {parameter.ParameterType.Name}";
            }

            foreach (var local in method.GetMethodBody()?.LocalVariables.Where(l => IsFloatingPoint(l.LocalType)) ?? [])
            {
                yield return $"{type.FullName}.{method.Name}: local variable of type {local.LocalType.Name}";
            }
        }
    }

    private static bool IsFloatingPoint(Type type) =>
        type == typeof(double)
        || type == typeof(float)
        || (type.HasElementType && IsFloatingPoint(type.GetElementType()!))
        || (type.IsGenericType && type.GetGenericArguments().Any(IsFloatingPoint));
}
