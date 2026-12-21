using ErpCore.Infrastructure.Modules;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// Rule 4: implementation types are internal. The exceptions are the module entry point the host registers and the
/// handler types in <c>ErpCore.Modules.&lt;M&gt;.Handlers</c>: Wolverine's convention discovers public handler types only, and a
/// public method cannot take an internal service. The allow-list is the namespace, so a new handler needs no edit here; anything
/// public outside it, or a public type in that namespace that is not a static handler class, still fails.
/// </summary>
public sealed class VisibilityTests
{
    [Fact]
    public void The_only_public_types_of_a_module_are_its_entry_point_and_its_handlers()
    {
        var violations = new List<string>();

        foreach (var module in Solution.Modules)
        {
            var entryPoint = $"ErpCore.Modules.{module.Name}.{module.Name}Module";
            var handlers = $"ErpCore.Modules.{module.Name}.Handlers";
            var exported = module.Implementation.GetExportedTypes();

            violations.AddRange(exported
                .Where(type => type.FullName != entryPoint && type.Namespace != handlers)
                .Select(type => $"{type.FullName} is public; only `.Contracts`, the module entry point and `.Handlers` may be public"));

            // Beside the handlers only static classes (they cannot be created) and the port interfaces they take.
            violations.AddRange(exported
                .Where(type => type.Namespace == handlers && !type.IsInterface && !(type.IsAbstract && type.IsSealed))
                .Select(type => $"{type.FullName} is public in .Handlers; only a static class or an interface may be"));

            var entry = exported.SingleOrDefault(type => type.FullName == entryPoint);
            if (entry is null || !entry.IsSealed || !typeof(IModule).IsAssignableFrom(entry))
            {
                violations.Add($"{module.Name} must expose exactly one `public sealed class {module.Name}Module : IModule`");
            }
        }

        Assert.Empty(violations);
    }
}
