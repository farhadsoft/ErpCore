using System.Reflection;
using System.Runtime.CompilerServices;

namespace ErpCore.ArchitectureTests;

/// <summary>Rule 7: Ledger journal entries are append-only; a correction is a reversal (storno) entry.</summary>
public sealed class AppendOnlyJournalTests
{
    private const BindingFlags AllDeclared =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly string[] MutatingPrefixes = ["Update", "Delete", "Remove", "Set"];

    [Fact]
    public void A_posted_entry_is_corrected_only_by_reversal()
    {
        var ledger = Solution.Modules.Single(m => m.Name == "Ledger").Implementation;
        var entry = ledger.GetType("ErpCore.Modules.Ledger.Domain.JournalEntry");

        Assert.NotNull(entry);
        Assert.NotNull(ledger.GetType("ErpCore.Modules.Ledger.Domain.JournalLine"));
        var reverse = entry.GetMethod("Reverse", [typeof(DateOnly)]);
        Assert.NotNull(reverse);
        Assert.Equal(entry, reverse.ReturnType);
    }

    [Fact]
    public void Journal_types_expose_no_way_to_change_a_posted_entry()
    {
        var ledger = Solution.Modules.Single(m => m.Name == "Ledger").Implementation;
        var journalTypes = ledger.GetTypes()
            .Where(type => type.Namespace == "ErpCore.Modules.Ledger.Domain" && (type.Name == "JournalEntry" || type.Name == "JournalLine"));
        var violations = new List<string>();

        foreach (var type in journalTypes)
        {
            // init and private setters are fine: the first is construction-only, the second is how EF Core materializes the entity.
            foreach (var property in type.GetProperties(AllDeclared))
            {
                var setter = property.SetMethod;
                var initOnly = setter?.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) ?? false;
                if (setter is { IsPrivate: false } && !initOnly)
                {
                    violations.Add($"{type.Name}.{property.Name} has a non-private setter");
                }
            }

            violations.AddRange(type.GetFields(AllDeclared)
                .Where(field => !field.IsPrivate && !field.IsInitOnly && !field.IsLiteral)
                .Select(field => $"{type.Name}.{field.Name} is a mutable non-private field"));

            violations.AddRange(type.GetMethods(AllDeclared)
                .Where(method => !method.IsSpecialName && MutatingPrefixes.Any(prefix => method.Name.StartsWith(prefix, StringComparison.Ordinal)))
                .Select(method => $"{type.Name}.{method.Name} looks like a mutation; corrections are reversal entries"));
        }

        Assert.Empty(violations);
    }
}
