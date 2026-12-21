using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.ArchitectureTests;

/// <summary>Rule 6: every entity key is a single strongly typed ID. No int/serial keys.</summary>
public sealed class StronglyTypedIdTests
{
    [Fact]
    public void Every_entity_has_a_single_strongly_typed_key()
    {
        var violations = new List<string>();

        foreach (var (module, context, model) in ModelFactory.TenantOwnedModels())
        {
            // Owned types are stored with their owner and have no key of their own.
            foreach (var entity in model.GetEntityTypes().Where(e => !e.IsOwned()))
            {
                var key = entity.FindPrimaryKey();
                if (key is null || key.Properties.Count != 1 || !typeof(IStronglyTypedId).IsAssignableFrom(key.Properties[0].ClrType))
                {
                    var actual = key is null ? "no key" : string.Join(", ", key.Properties.Select(p => $"{p.Name}: {p.ClrType.Name}"));
                    violations.Add($"{module.Name}.{context.Name}: {entity.ClrType.Name} has {actual}; expected one IStronglyTypedId property");
                }
            }
        }

        Assert.Empty(violations);
    }
}
