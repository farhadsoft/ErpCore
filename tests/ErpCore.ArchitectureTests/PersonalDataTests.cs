using System.Reflection;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// A property whose name looks personal (an email, a phone number, a name, an address, a tax id) must say which it is: personal data,
/// which the audit trail blanks out, or explicitly not, with the reason. Silence is what leaks a customer's address into a trail.
/// </summary>
public sealed class PersonalDataTests
{
    private static readonly string[] PersonalLookingNames =
    [
        "Email",
        "Phone",
        "PhoneNumber",
        "FirstName",
        "LastName",
        "FullName",
        "TaxId",
        "SecondTaxId",
        "Iban",
        "AddressLine1",
        "AddressLine2",
        "Street",
        "PostalCode",
    ];

    [Fact]
    public void A_personal_looking_property_is_declared_personal_or_explicitly_not()
    {
        var violations = new List<string>();
        var declared = 0;

        foreach (var type in Solution.ModuleImplementations.SelectMany(assembly => assembly.GetTypes()))
        {
            if (type.Namespace is null || !type.Namespace.Contains(".Domain", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!PersonalLookingNames.Contains(property.Name, StringComparer.Ordinal))
                {
                    continue;
                }

                declared++;
                if (!HasAttribute(property, "PersonalDataAttribute") && !HasAttribute(property, "NotPersonalDataAttribute"))
                {
                    violations.Add($"{type.FullName}.{property.Name} looks personal but carries neither [PersonalData] nor [NotPersonalData(\"reason\")]");
                }
            }
        }

        // Non-vacuity: the domain does have such properties (Tenant.TaxId at least).
        Assert.True(declared > 0, "the scan found no personal-looking property at all");
        Assert.Empty(violations);
    }

    /// <summary>Matched by name, including the attributes that derive from the framework's: <c>[ProtectedPersonalData]</c> counts.</summary>
    private static bool HasAttribute(PropertyInfo property, string name) =>
        property.GetCustomAttributes(inherit: true).Any(attribute =>
            attribute.GetType().Name.EndsWith(name, StringComparison.Ordinal));
}
