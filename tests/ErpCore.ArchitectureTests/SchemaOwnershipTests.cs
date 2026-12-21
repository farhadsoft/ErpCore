using ErpCore.ArchitectureTests;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.ArchitectureTests;

/// <summary>Rule 2: each module owns exactly one DbContext and one PostgreSQL schema, named after the module.</summary>
public sealed class SchemaOwnershipTests
{
    /// <summary>
    /// The modules that own no schema on purpose. Reporting composes the owner modules' figures through their query contracts and
    /// stores nothing, so it has no context to own. The list is explicit: a module that forgets its context fails this test.
    /// </summary>
    private static readonly string[] Schemaless = ["Reporting"];

    [Fact]
    public void Each_module_has_exactly_one_DbContext_on_a_schema_named_after_the_module()
    {
        var violations = new List<string>();
        var schemas = new List<string>();

        foreach (var module in Solution.Modules)
        {
            var contexts = ModelFactory.ContextsOf(module).ToList();
            if (contexts.Count == 0 && Schemaless.Contains(module.Name, StringComparer.Ordinal))
            {
                continue;
            }

            if (contexts.Count != 1)
            {
                violations.Add($"{module.Name} declares {contexts.Count} DbContext types, expected exactly 1");
                continue;
            }

            var schema = ModelFactory.Build(contexts[0]).GetDefaultSchema();
            if (schema != module.Schema)
            {
                violations.Add($"{module.Name}: {contexts[0].Name} uses schema '{schema}', expected '{module.Schema}'");
            }

            schemas.Add(schema ?? string.Empty);
        }

        Assert.Empty(violations);
        Assert.Equal(schemas.Count, schemas.Distinct().Count());
    }

    [Fact]
    public void DbContexts_are_declared_only_in_module_implementation_assemblies()
    {
        var elsewhere = new[] { Solution.SharedKernel, Solution.PluginContracts, Solution.Infrastructure }
            .Concat(Solution.Modules.Select(m => m.Contracts))
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !type.IsAbstract && typeof(DbContext).IsAssignableFrom(type))
            .Select(type => type.FullName)
            .ToList();

        Assert.Empty(elsewhere);
    }
}
