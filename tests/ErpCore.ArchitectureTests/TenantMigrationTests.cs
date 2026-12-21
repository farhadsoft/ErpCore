using System.Reflection;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// Rule 9, the SQL half. <see cref="TenantOwnershipTests"/> checks the model; this checks what the migrations run: the migration
/// that creates the table of a tenant-owned entity also enables row-level security on it and grants it to the runtime role.
/// The integration tests prove the policies against a real PostgreSQL.
/// </summary>
public sealed class TenantMigrationTests
{
    [Fact]
    public void A_migration_that_creates_a_tenant_owned_table_also_enables_rls_and_grants_it()
    {
        var scanned = new List<string>();
        var violations = new List<string>();

        foreach (var (module, context, model) in ModelFactory.AllModels())
        {
            var tenantTables = model.GetEntityTypes()
                .Where(entity => !entity.IsOwned() && typeof(ITenantOwned).IsAssignableFrom(entity.ClrType))
                .Select(entity => (entity.GetSchema(), entity.GetTableName()))
                .ToHashSet();

            foreach (var migration in MigrationsOf(module, context))
            {
                var operations = migration.UpOperations;
                var statements = operations.OfType<SqlOperation>().Select(operation => operation.Sql).ToList();

                foreach (var create in operations.OfType<CreateTableOperation>().Where(create => tenantTables.Contains((create.Schema, create.Name))))
                {
                    var table = $"{create.Schema}.{create.Name}";
                    scanned.Add(table);

                    if (!statements.Contains(RlsSql.EnableFor(create.Schema!, create.Name))
                        && !statements.Contains(RlsSql.EnableForUserOrTenant(create.Schema!, create.Name)))
                    {
                        violations.Add($"{table}: RlsSql.EnableFor or RlsSql.EnableForUserOrTenant missing in {migration.GetType().Name}");
                    }

                    if (!Enum.GetValues<TablePrivileges>().Any(privileges => statements.Contains(RlsSql.GrantApp(create.Schema!, create.Name, privileges))))
                    {
                        violations.Add($"{table}: RlsSql.GrantApp missing in {migration.GetType().Name}");
                    }
                }
            }
        }

        // Non-vacuity: the scan reached at least one table, so an empty violation list means something.
        Assert.NotEmpty(scanned);
        Assert.Empty(violations);
    }

    private static IEnumerable<Migration> MigrationsOf(ModuleAssemblies module, Type context) =>
        module.Implementation.GetTypes()
            .Where(type => !type.IsAbstract && typeof(Migration).IsAssignableFrom(type))
            .Where(type => type.GetCustomAttribute<DbContextAttribute>()?.ContextType == context)
            .Select(type => (Migration)Activator.CreateInstance(type)!);
}
