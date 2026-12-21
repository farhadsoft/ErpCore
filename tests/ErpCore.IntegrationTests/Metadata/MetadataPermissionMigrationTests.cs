using ErpCore.Modules.Identity.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// The permission rename reaches the companies that already exist: a role row stored as <c>metadata.entities.read</c> becomes
/// <c>metadata.definitions.read</c>, and it also receives <c>metadata.records.read</c>, because the split must not take away reading
/// the values a member could already see.
/// </summary>
public sealed class MetadataPermissionMigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_stored_old_permission_is_renamed_and_gains_the_records_read()
    {
        var tenant = Guid.CreateVersion7();
        var role = Guid.CreateVersion7();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await SeedAsync(owner, tenant, role, "metadata.entities.read");

        await ApplyRenameAsync(owner);

        Assert.Equal(
            ["metadata.definitions.read", "metadata.records.read"],
            await PermissionsAsync(owner, role));
    }

    [Fact]
    public async Task A_role_that_already_has_the_new_permissions_is_left_alone()
    {
        var tenant = Guid.CreateVersion7();
        var role = Guid.CreateVersion7();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await SeedAsync(owner, tenant, role, "metadata.definitions.read");

        await ApplyRenameAsync(owner);

        // Running the rename twice must not duplicate a row: the primary key is (role, permission).
        Assert.Equal(
            ["metadata.definitions.read", "metadata.records.read"],
            await PermissionsAsync(owner, role));
    }

    private static async Task ApplyRenameAsync(NpgsqlConnection owner)
    {
        foreach (var operation in new RenameMetadataReadPermission().UpOperations.OfType<SqlOperation>())
        {
            await TestDatabase.ExecuteAsync(owner, operation.Sql, Ct);
        }
    }

    [Fact]
    public async Task An_existing_accountant_role_gains_records_write_and_a_warehouse_role_does_not()
    {
        var tenant = Guid.CreateVersion7();
        var accountant = Guid.CreateVersion7();
        var warehouse = Guid.CreateVersion7();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
             INSERT INTO identity.tenants (id, name, country_code, base_currency, tax_id, created_at)
             VALUES ('{tenant}', 'Grant probe', 'PL', 'PLN', NULL, now());
             INSERT INTO identity.tenant_roles (id, tenant_id, name)
             VALUES ('{accountant}', '{tenant}', 'Accountant'), ('{warehouse}', '{tenant}', 'Warehouse');
             INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id)
             VALUES ('{accountant}', 'metadata.records.read', '{tenant}'),
                    ('{warehouse}', 'metadata.records.read', '{tenant}');
             """,
            Ct);

        foreach (var operation in new GrantAccountantRecordsWrite().UpOperations.OfType<SqlOperation>())
        {
            await TestDatabase.ExecuteAsync(owner, operation.Sql, Ct);
        }

        Assert.Equal(
            ["metadata.records.read", "metadata.records.write"],
            await PermissionsAsync(owner, accountant));
        Assert.Equal(["metadata.records.read"], await PermissionsAsync(owner, warehouse));
    }

    private static async Task SeedAsync(NpgsqlConnection owner, Guid tenant, Guid role, string permission) =>
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
             INSERT INTO identity.tenants (id, name, country_code, base_currency, tax_id, created_at)
             VALUES ('{tenant}', 'Rename probe', 'PL', 'PLN', NULL, now());
             INSERT INTO identity.tenant_roles (id, tenant_id, name)
             VALUES ('{role}', '{tenant}', 'Probe');
             INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id)
             VALUES ('{role}', '{permission}', '{tenant}');
             """,
            Ct);

    private static async Task<List<string>> PermissionsAsync(NpgsqlConnection owner, Guid role) =>
        await TestDatabase.StringsAsync(
            owner,
            $"SELECT permission FROM identity.tenant_role_permissions WHERE role_id = '{role}' ORDER BY permission",
            Ct);
}
