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
