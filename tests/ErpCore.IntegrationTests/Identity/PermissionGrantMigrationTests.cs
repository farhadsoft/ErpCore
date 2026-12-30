using System.Globalization;
using System.Text;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// The data-only migrations that hand a module's permissions to the starter roles must reach a database that already holds companies,
/// not only one they create themselves. Each test migrates to the revision before the grant, seeds two companies with the
/// starter roles plus one role the migration does not know, migrates to latest, and reads what each role ended up with.
/// </summary>
public sealed class PermissionGrantMigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string BeforeReportingGrant = "20261128212538_GrantSalesCreditPermission";

    private const string BeforePaymentsGrant = "20261128105003_GrantLedgerPermissions";

    private const string BeforeCostGrant = "20261217230053_AddSessionLifetime";

    private const string CostGrant = "20261222120000_GrantInventoryCostRead";

    private const string BeforeCreditPriceGrant = "20261222131000_AddTenantTimeZone";

    private const string BeforeEmployeeGrant = "20261223030000_AddEmployees";

    private const string CreditPriceGrant = "20261222140000_GrantSalesCreditPrice";

    private const string BeforeRefundGrant = "20261224030000_AddTenantClosedUntil";

    private const string RefundGrant = "20261224040000_GrantRefundReverseAndSellerRights";

    private const string TransferReceiveGrant = "20261224160000_GrantTransferReceive";

    private const string ShopManagerRole = "20261224230500_AddShopManagerRole";

    private const string BeforeCashierNarrowing = "20261227183302_AddWorkerSignIn";

    private const string CashierNarrowing = "20261228100000_NarrowCashierCustomerRight";

    private const string PriceEditorRole = "20261229150000_AddPriceEditorRole";

    private const string ProbeGrantId = "29990101000000_ProbeGrant";

    private const string GrantRoleRefusal = "migrations require a role that bypasses row-level security";

    private const string ProbePassword = "probe";

    private const string ShopManager = "Shop manager";

    /// <summary>The roles companies had before the shop manager's.</summary>
    private static readonly string[] StarterRoles = ["Accountant", "Sales", "Warehouse"];

    private static readonly string[] CostRoles = ["Accountant", "Warehouse"];

    private static readonly string[] Countries = ["PL", "DE"];

    private static readonly string[] Currencies = ["PLN", "EUR"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reporting_permissions_reach_the_starter_roles_of_every_existing_company()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateAsync(database, BeforeReportingGrant);
            var tenants = await SeedCompaniesAsync(database);
            await MigrateAsync(database, target: null);

            var granted = await ReadPermissionsAsync(database);

            foreach (var tenant in tenants)
            {
                Assert.Equal(
                    ["reporting.dashboard", "reporting.export", "reporting.receivables", "reporting.sales", "reporting.stock"],
                    Permissions(granted, tenant, "Accountant", "reporting."));
                Assert.Equal(["reporting.dashboard", "reporting.sales"], Permissions(granted, tenant, "Sales", "reporting."));
                Assert.Empty(Permissions(granted, tenant, "Warehouse", "reporting."));
            }
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task Payments_permissions_reach_the_starter_roles_of_every_existing_company()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateAsync(database, BeforePaymentsGrant);
            var tenants = await SeedCompaniesAsync(database);
            await MigrateAsync(database, target: null);

            var granted = await ReadPermissionsAsync(database);

            foreach (var tenant in tenants)
            {
                // Not payments.out: no migration gives a new right to a role by its name (decision 143).
                Assert.Equal(["payments.read", "payments.refund", "payments.reverse", "payments.write"], Permissions(granted, tenant, "Accountant", "payments."));
                Assert.Equal(["payments.read", "payments.refund", "payments.write"], Permissions(granted, tenant, "Sales", "payments."));
                Assert.Empty(Permissions(granted, tenant, "Warehouse", "payments."));
            }
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task The_cost_permission_reaches_the_accountant_and_warehouse_of_every_existing_company_and_leaves_a_trail()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            // An installation that upgrades: every module is there, companies exist, then the grant runs.
            await MigrateEveryModuleAsync(database);
            await MigrateAsync(database, BeforeCostGrant);
            var tenants = await SeedCompaniesAsync(database);
            foreach (var tenant in tenants)
            {
                await ExecuteAsync(DatabaseConnection(database), $"""
                    INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES ('{Guid.CreateVersion7()}', '{tenant}', 'Own role');
                    INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'inventory.write' FROM identity.tenant_roles WHERE tenant_id = '{tenant}' AND name = 'Own role'
                    """);
            }

            await MigrateAsync(database, target: null);

            var granted = await ReadPermissionsAsync(database);
            foreach (var tenant in tenants)
            {
                Assert.Equal(["inventory.cost.read"], Permissions(granted, tenant, "Accountant", "inventory.cost."));
                Assert.Equal(["inventory.cost.read"], Permissions(granted, tenant, "Warehouse", "inventory.cost."));
                Assert.Empty(Permissions(granted, tenant, "Sales", "inventory.cost."));
                Assert.Equal(["inventory.write"], Permissions(granted, tenant, "Own role", "inventory."));
            }

            Assert.Equal(
                Sorted([.. tenants.SelectMany(tenant => CostRoles
                    .Select(role => Entry(tenant, role, "Created", null, "inventory.cost.read")))]),
                await ReadTrailAsync(database, CostGrant));

            await MigrateAsync(database, BeforeCostGrant);

            Assert.DoesNotContain(await ReadPermissionsAsync(database), row => row.Permission == "inventory.cost.read");
            Assert.Equal(8, (await ReadTrailAsync(database, CostGrant)).Length);
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task The_employee_read_permission_reaches_the_posting_roles_of_every_existing_company()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateAsync(database, BeforeEmployeeGrant);
            var tenants = await SeedCompaniesAsync(database);
            await MigrateAsync(database, target: null);

            var granted = await ReadPermissionsAsync(database);
            foreach (var tenant in tenants)
            {
                foreach (var role in StarterRoles)
                {
                    Assert.Equal(["identity.employees.read"], Permissions(granted, tenant, role, "identity.employees."));
                }
            }
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task The_price_credit_permission_reaches_the_accountant_of_every_existing_company_and_leaves_a_trail()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateEveryModuleAsync(database);
            await MigrateAsync(database, BeforeCreditPriceGrant);
            var tenants = await SeedCompaniesAsync(database);
            foreach (var tenant in tenants)
            {
                await ExecuteAsync(DatabaseConnection(database), $"""
                    INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES ('{Guid.CreateVersion7()}', '{tenant}', 'Own role');
                    INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'sales.credit' FROM identity.tenant_roles WHERE tenant_id = '{tenant}' AND name = 'Own role'
                    """);
            }

            await MigrateAsync(database, target: null);

            var granted = await ReadPermissionsAsync(database);
            foreach (var tenant in tenants)
            {
                Assert.Equal(["sales.credit_price"], Permissions(granted, tenant, "Accountant", "sales."));
                Assert.DoesNotContain("sales.credit_price", Permissions(granted, tenant, "Sales", "sales."));
                Assert.Empty(Permissions(granted, tenant, "Warehouse", "sales."));
                Assert.Equal(["sales.credit"], Permissions(granted, tenant, "Own role", "sales."));
            }

            Assert.Equal(
                Sorted([.. tenants.Select(tenant => Entry(tenant, "Accountant", "Created", null, "sales.credit_price"))]),
                await ReadTrailAsync(database, CreditPriceGrant));

            await MigrateAsync(database, BeforeCreditPriceGrant);

            Assert.DoesNotContain(await ReadPermissionsAsync(database), row => row.Permission == "sales.credit_price");
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task The_money_back_rights_reach_the_accountant_and_the_seller_of_every_existing_company_and_leave_a_trail()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateEveryModuleAsync(database);
            await MigrateAsync(database, BeforeRefundGrant);
            var tenants = await SeedCompaniesAsync(database);
            foreach (var tenant in tenants)
            {
                await ExecuteAsync(DatabaseConnection(database), $"""
                    INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES ('{Guid.CreateVersion7()}', '{tenant}', 'Own role');
                    INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'payments.read' FROM identity.tenant_roles WHERE tenant_id = '{tenant}' AND name = 'Own role'
                    """);
            }

            await MigrateAsync(database, RefundGrant);

            var granted = await ReadPermissionsAsync(database);
            foreach (var tenant in tenants)
            {
                Assert.Equal(["payments.refund", "payments.reverse"], Permissions(granted, tenant, "Accountant", string.Empty));
                Assert.Equal(["payments.refund", "payments.write", "sales.credit"], Permissions(granted, tenant, "Sales", string.Empty));
                Assert.Empty(Permissions(granted, tenant, "Warehouse", string.Empty));
                Assert.Equal(["payments.read"], Permissions(granted, tenant, "Own role", string.Empty));
            }

            Assert.Equal(
                Sorted(
                [
                    .. tenants.Select(tenant => Entry(tenant, "Accountant", "Created", null, "payments.refund, payments.reverse")),
                    .. tenants.Select(tenant => Entry(tenant, "Sales", "Created", null, "payments.refund, payments.write, sales.credit")),
                ]),
                await ReadTrailAsync(database, RefundGrant));

            await MigrateAsync(database, BeforeRefundGrant);

            // Down takes back exactly what Up gave.
            Assert.All(await ReadPermissionsAsync(database), row => Assert.Equal(("Own role", "payments.read"), (row.Role, row.Permission)));
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task The_receive_right_reaches_the_seller_and_the_warehouse_of_every_existing_company_and_no_other_role()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateEveryModuleAsync(database);
            await MigrateAsync(database, RefundGrant);
            var tenants = await SeedCompaniesAsync(database);
            foreach (var tenant in tenants)
            {
                await ExecuteAsync(DatabaseConnection(database), $"""
                    INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES ('{Guid.CreateVersion7()}', '{tenant}', 'Own role')
                    """);
            }

            await MigrateAsync(database, TransferReceiveGrant);

            var granted = await ReadPermissionsAsync(database);
            foreach (var tenant in tenants)
            {
                Assert.Equal(["inventory.transfer.receive"], Permissions(granted, tenant, "Sales", string.Empty));
                Assert.Equal(["inventory.transfer.receive"], Permissions(granted, tenant, "Warehouse", string.Empty));
                Assert.Empty(Permissions(granted, tenant, "Accountant", string.Empty));
                Assert.Empty(Permissions(granted, tenant, "Own role", string.Empty));
            }

            Assert.Equal(
                Sorted(
                [
                    .. tenants.Select(tenant => Entry(tenant, "Sales", "Created", null, "inventory.transfer.receive")),
                    .. tenants.Select(tenant => Entry(tenant, "Warehouse", "Created", null, "inventory.transfer.receive")),
                ]),
                await ReadTrailAsync(database, TransferReceiveGrant));

            await MigrateAsync(database, RefundGrant);

            Assert.Empty(await ReadPermissionsAsync(database));
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task The_shop_manager_role_reaches_every_existing_company_with_nobody_in_it_and_leaves_a_trail()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateEveryModuleAsync(database);
            await MigrateAsync(database, TransferReceiveGrant);
            var tenants = await SeedCompaniesAsync(database);
            await ExecuteAsync(DatabaseConnection(database), RoleSql(tenants[0], "Own role", "sales.read"));

            await MigrateAsync(database, ShopManagerRole);

            // What a new company gets, so a right added to Sales or to the shop manager later needs a migration as well.
            var expected = Modules.Identity.Domain.StarterRoles.All
                .Single(role => role.Name == ShopManager).Permissions.Order(StringComparer.Ordinal).ToArray();
            var granted = await ReadPermissionsAsync(database);
            foreach (var tenant in tenants)
            {
                Assert.Equal(expected, Permissions(granted, tenant, ShopManager, string.Empty));
                Assert.All(StarterRoles, role => Assert.Empty(Permissions(granted, tenant, role, string.Empty)));
            }

            Assert.Equal(["sales.read"], Permissions(granted, tenants[0], "Own role", string.Empty));
            Assert.True(await ScalarBooleanAsync(DatabaseConnection(database), "SELECT NOT EXISTS (SELECT 1 FROM identity.membership_roles)"));
            Assert.Equal(
                Sorted([.. tenants.Select(tenant => Entry(tenant, ShopManager, "Created", null, string.Join(", ", expected)))]),
                await ReadTrailAsync(database, ShopManagerRole));
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task The_cashier_of_every_existing_company_swaps_writing_parties_for_adding_a_customer_and_leaves_a_trail()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateEveryModuleAsync(database);
            await MigrateAsync(database, BeforeCashierNarrowing);
            var tenants = await SeedCompaniesAsync(database);
            foreach (var tenant in tenants)
            {
                await ExecuteAsync(DatabaseConnection(database), RoleSql(tenant, "Cashier", "parties.write"));
                await ExecuteAsync(DatabaseConnection(database), RoleSql(tenant, "Own role", "parties.write"));
                await ExecuteAsync(DatabaseConnection(database), $"""
                    INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                    SELECT tenant_id, id, 'parties.write' FROM identity.tenant_roles WHERE tenant_id = '{tenant}' AND name = 'Sales'
                    """);
            }

            await MigrateAsync(database, CashierNarrowing);

            var granted = await ReadPermissionsAsync(database);
            foreach (var tenant in tenants)
            {
                Assert.Equal(["parties.add_customer"], Permissions(granted, tenant, "Cashier", "parties."));
                Assert.Equal(["parties.write"], Permissions(granted, tenant, "Sales", "parties."));
                Assert.Equal(["parties.write"], Permissions(granted, tenant, "Own role", "parties."));
                Assert.Empty(Permissions(granted, tenant, "Accountant", "parties."));
            }

            Assert.Equal(
                Sorted([.. tenants.SelectMany(tenant => new[]
                {
                    Entry(tenant, "Cashier", "Created", null, "parties.add_customer"),
                    Entry(tenant, "Cashier", "Deleted", "parties.write", null),
                })]),
                await ReadTrailAsync(database, CashierNarrowing));

            await MigrateAsync(database, BeforeCashierNarrowing);

            var back = await ReadPermissionsAsync(database);
            Assert.All(tenants, tenant => Assert.Equal(["parties.write"], Permissions(back, tenant, "Cashier", "parties.")));
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task The_price_editor_role_reaches_every_existing_company_with_nobody_in_it_and_is_taken_back()
    {
        const string PriceEditor = "Price editor";
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateEveryModuleAsync(database);
            await MigrateAsync(database, CashierNarrowing);
            var tenants = await SeedCompaniesAsync(database);

            await MigrateAsync(database, PriceEditorRole);

            // No other role gets the right: selling at a price of one's own is given by the administrator.
            var granted = await ReadPermissionsAsync(database);
            Assert.Equal(
                tenants.Select(tenant => (tenant, PriceEditor, "sales.price.edit")).Order(),
                granted.Select(row => (row.TenantId, row.Role, row.Permission)).Order());
            Assert.True(await ScalarBooleanAsync(DatabaseConnection(database), "SELECT NOT EXISTS (SELECT 1 FROM identity.membership_roles)"));
            Assert.Equal(
                Sorted([.. tenants.Select(tenant => Entry(tenant, PriceEditor, "Created", null, "sales.price.edit"))]),
                await ReadTrailAsync(database, PriceEditorRole));

            await MigrateAsync(database, CashierNarrowing);

            Assert.Empty(await ReadPermissionsAsync(database));
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task A_company_with_its_own_role_named_shop_manager_keeps_it_as_it_is()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateEveryModuleAsync(database);
            await MigrateAsync(database, TransferReceiveGrant);
            var tenants = await SeedCompaniesAsync(database);
            await ExecuteAsync(DatabaseConnection(database), RoleSql(tenants[0], ShopManager, "sales.read"));

            await MigrateAsync(database, ShopManagerRole);

            var granted = await ReadPermissionsAsync(database);
            Assert.Equal(["sales.read"], Permissions(granted, tenants[0], ShopManager, string.Empty));
            Assert.Contains("payments.shop_expense", Permissions(granted, tenants[1], ShopManager, string.Empty));
            Assert.StartsWith($"{tenants[1]}|", Assert.Single(await ReadTrailAsync(database, ShopManagerRole)), StringComparison.Ordinal);

            await MigrateAsync(database, TransferReceiveGrant);

            // Down takes back only what Up added.
            var left = Assert.Single(await ReadPermissionsAsync(database));
            Assert.Equal((tenants[0], ShopManager, "sales.read"), (left.TenantId, left.Role, left.Permission));
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task Taking_the_shop_manager_role_back_leaves_it_where_a_member_has_it()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateEveryModuleAsync(database);
            await MigrateAsync(database, TransferReceiveGrant);
            var tenants = await SeedCompaniesAsync(database);
            await MigrateAsync(database, ShopManagerRole);
            var before = Permissions(await ReadPermissionsAsync(database), tenants[0], ShopManager, string.Empty);

            // The user need not exist, so the foreign keys are off for this one row.
            await ExecuteAsync(DatabaseConnection(database), $"""
                BEGIN;
                SET LOCAL session_replication_role = replica;
                INSERT INTO identity.membership_roles (membership_id, role_id, tenant_id)
                SELECT gen_random_uuid(), id, tenant_id FROM identity.tenant_roles WHERE tenant_id = '{tenants[0]}' AND name = '{ShopManager}';
                COMMIT;
                """);

            await MigrateAsync(database, TransferReceiveGrant);

            var left = await ReadPermissionsAsync(database);
            Assert.Equal(before, Permissions(left, tenants[0], ShopManager, string.Empty));
            Assert.All(left, row => Assert.Equal((tenants[0], ShopManager), (row.TenantId, row.Role)));
            Assert.True(await ScalarBooleanAsync(DatabaseConnection(database), $"""
                SELECT count(*) = 1 AND bool_and(tenant_id = '{tenants[0]}') FROM identity.tenant_roles WHERE name = '{ShopManager}'
                """));
            Assert.True(await ScalarBooleanAsync(DatabaseConnection(database), $"""
                SELECT count(*) = 1 AND bool_and(tenant_id = '{tenants[1]}' AND entity_type = 'RolePermission' AND user_id IS NULL
                                                 AND changes -> 0 ->> 'old' = '{ShopManager}' AND changes -> 1 ->> 'old' = '{string.Join(", ", before)}')
                  FROM audit.entries WHERE correlation_id = '{ShopManagerRole}' AND action = 'Deleted'
                """));

            // Going up again changes nothing for that company and adds the role back to the other.
            await MigrateAsync(database, ShopManagerRole);
            var again = await ReadPermissionsAsync(database);
            Assert.All(tenants, tenant => Assert.Equal(before, Permissions(again, tenant, ShopManager, string.Empty)));
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task A_non_superuser_owner_migrates_the_reporting_grant_into_nothing()
    {
        // The failure the guard in DatabaseMigrator prevents, shown without it: FORCE RLS filters the table's own owner, so the
        // grant's SELECT reads no company, inserts nothing, and the migration still records itself as applied. Only a role that
        // bypasses RLS (superuser or BYPASSRLS) sees every company's roles.
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, BeforeReportingGrant, role);
            await SeedCompaniesAsync(database, role);
            await MigrateAsync(database, "20261129190000_GrantReportingPermissions", role);

            var granted = await ReadPermissionsAsync(database);

            Assert.True(await ScalarBooleanAsync(DatabaseConnection(database), """
                SELECT EXISTS (SELECT 1 FROM public.__ef_history_identity
                                WHERE migration_id = '20261129190000_GrantReportingPermissions')
                """));
            Assert.DoesNotContain(granted, row => row.Permission.StartsWith("reporting.", StringComparison.Ordinal));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Migrations_refuse_a_role_that_row_level_security_filters()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            var configuration = Configuration(new NpgsqlConnectionStringBuilder(DatabaseConnection(database))
            {
                Username = role,
                Password = ProbePassword,
            }.ConnectionString);

            var services = new ServiceCollection();
            foreach (var module in PostgresFixture.CreateModules())
            {
                module.Register(services, configuration);
            }

            await using var provider = services.BuildServiceProvider();

            var refused = await Assert.ThrowsAsync<InvalidOperationException>(
                () => DatabaseMigrator.MigrateAllAsync(provider, configuration, Ct));

            Assert.StartsWith(GrantRoleRefusal, refused.Message, StringComparison.Ordinal);
            Assert.True(await ScalarBooleanAsync(DatabaseConnection(database), "SELECT to_regclass('public.__ef_history_identity') IS NULL"));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task The_helper_records_one_audit_entry_for_every_role_it_changes_and_none_for_the_others()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateEveryModuleAsync(database);
            var tenants = await SeedCompaniesAsync(database);
            var (first, second) = (tenants[0], tenants[1]);

            // In the second company the accountant already has both permissions and the warehouse one of them.
            await ExecuteAsync(DatabaseConnection(database), $"""
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT r.tenant_id, r.id, p.permission
                  FROM identity.tenant_roles r
                 CROSS JOIN (VALUES ('probe.read'), ('probe.export')) AS p(permission)
                 WHERE r.tenant_id = '{second}' AND (r.name = 'Accountant' OR (r.name = 'Warehouse' AND p.permission = 'probe.read'))
                """);

            await ApplyAsync(database, builder => builder.GrantPermissions(new ProbeGrant(), ["Accountant", "Warehouse"], ["probe.read", "probe.export"]));

            var granted = await ReadPermissionsAsync(database);
            foreach (var tenant in tenants)
            {
                Assert.Equal(["probe.export", "probe.read"], Permissions(granted, tenant, "Accountant", "probe."));
                Assert.Equal(["probe.export", "probe.read"], Permissions(granted, tenant, "Warehouse", "probe."));
                Assert.Empty(Permissions(granted, tenant, "Sales", "probe."));
            }

            Assert.Equal(
                Sorted(
                    Entry(first, "Accountant", "Created", null, "probe.export, probe.read"),
                    Entry(first, "Warehouse", "Created", null, "probe.export, probe.read"),
                    Entry(second, "Warehouse", "Created", null, "probe.export")),
                await ReadTrailAsync(database, ProbeGrantId));

            // Running it again changes nothing, so it records nothing.
            await ApplyAsync(database, builder => builder.GrantPermissions(new ProbeGrant(), ["Accountant", "Warehouse"], ["probe.read", "probe.export"]));
            Assert.Equal(3, (await ReadTrailAsync(database, ProbeGrantId)).Length);

            await ApplyAsync(database, builder => builder.RevokePermissions(new ProbeGrant(), ["Accountant", "Sales"], ["probe.export"]));

            var left = await ReadPermissionsAsync(database);
            foreach (var tenant in tenants)
            {
                Assert.Equal(["probe.read"], Permissions(left, tenant, "Accountant", "probe."));
                Assert.Equal(["probe.export", "probe.read"], Permissions(left, tenant, "Warehouse", "probe."));
            }

            Assert.Equal(
                Sorted(
                    Entry(first, "Accountant", "Deleted", "probe.export", null),
                    Entry(second, "Accountant", "Deleted", "probe.export", null)),
                (await ReadTrailAsync(database, ProbeGrantId)).Where(entry => entry.Contains("Deleted", StringComparison.Ordinal)).ToArray());
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task The_helper_still_grants_before_the_audit_table_exists()
    {
        // Audit migrates after Identity, so this is what a grant meets on an empty database.
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateAsync(database, target: null);
            var tenants = await SeedCompaniesAsync(database);

            await ApplyAsync(database, builder => builder.GrantPermissions(new ProbeGrant(), ["Sales"], ["probe.read"]));

            var granted = await ReadPermissionsAsync(database);
            Assert.All(tenants, tenant => Assert.Equal(["probe.read"], Permissions(granted, tenant, "Sales", "probe.")));
            Assert.True(await ScalarBooleanAsync(DatabaseConnection(database), "SELECT to_regclass('audit.entries') IS NULL"));
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    private async Task MigrateEveryModuleAsync(string database)
    {
        var configuration = Configuration(DatabaseConnection(database));
        var services = new ServiceCollection();
        foreach (var module in PostgresFixture.CreateModules())
        {
            module.Register(services, configuration);
        }

        await using var provider = services.BuildServiceProvider();
        await DatabaseMigrator.MigrateAllAsync(provider, configuration, Ct);
    }

    private async Task ApplyAsync(string database, Action<MigrationBuilder> change)
    {
        var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        change(builder);
        foreach (var operation in builder.Operations.Cast<SqlOperation>())
        {
            await ExecuteAsync(DatabaseConnection(database), operation.Sql);
        }
    }

    /// <summary>A role the company made itself, with one permission.</summary>
    private static string RoleSql(Guid tenant, string name, string permission) => $"""
        INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{name}');
        INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
        SELECT tenant_id, id, '{permission}' FROM identity.tenant_roles WHERE tenant_id = '{tenant}' AND name = '{name}'
        """;

    private static string Entry(Guid tenant, string role, string action, string? old, string? @new) =>
        $"{tenant}|{role}|{action}|Role:{(action == "Deleted" ? role : null)}>{(action == "Created" ? role : null)}|Permission:{old}>{@new}";

    private static string[] Sorted(params string[] entries) => [.. entries.Order(StringComparer.Ordinal)];

    /// <summary>One migration's rows as text; a row with a user, another entity or another correlation id is left out, so it is missed.</summary>
    private async Task<string[]> ReadTrailAsync(string database, string migration)
    {
        const string Sql = """
            SELECT e.tenant_id::text || '|' || r.name || '|' || e.action || '|'
                   || string_agg((c.value ->> 'field') || ':' || coalesce(c.value ->> 'old', '') || '>' || coalesce(c.value ->> 'new', ''),
                                 '|' ORDER BY c.ordinality)
              FROM audit.entries e
              JOIN identity.tenant_roles r ON r.id::text = e.entity_id AND r.tenant_id = e.tenant_id
             CROSS JOIN LATERAL jsonb_array_elements(e.changes) WITH ORDINALITY AS c(value, ordinality)
             WHERE e.entity_type = 'RolePermission' AND e.user_id IS NULL AND e.correlation_id = @migration
             GROUP BY e.id, e.tenant_id, r.name, e.action
            """;

        var rows = new List<string>();
        await using var connection = new NpgsqlConnection(DatabaseConnection(database));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(Sql, connection);
        command.Parameters.AddWithValue("migration", migration);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(reader.GetString(0));
        }

        return Sorted([.. rows]);
    }

    /// <summary>
    /// One context over the owner connection, as <c>ModuleMigrator</c> builds it, stopped at <paramref name="target"/> so the
    /// companies can be seeded between the revision that creates the role tables and the revision that grants into them.
    /// </summary>
    private async Task MigrateAsync(string database, string? target, string? username = null)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        options.UseErpPostgres(DatabaseConnection(database, username), typeof(IdentityDbContext));

        await using var context = new IdentityDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    private async Task<Guid[]> SeedCompaniesAsync(string database, string? username = null)
    {
        var tenants = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
        var sql = new StringBuilder();
        for (var index = 0; index < tenants.Length; index++)
        {
            // FORCE RLS checks app.tenant_id for the table's owner too, so a seeded company is published before its rows.
            sql.AppendLine(CultureInfo.InvariantCulture, $"SET app.tenant_id = '{tenants[index]}';");
            sql.AppendLine(
                CultureInfo.InvariantCulture,
                $"INSERT INTO identity.tenants (id, name, country_code, base_currency, created_at) VALUES ('{tenants[index]}', 'Pilot {index + 1}', '{Countries[index]}', '{Currencies[index]}', now());");
            foreach (var role in StarterRoles)
            {
                sql.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES ('{Guid.CreateVersion7()}', '{tenants[index]}', '{role}');");
            }
        }

        await ExecuteAsync(DatabaseConnection(database, username), sql.ToString());
        return tenants;
    }

    private async Task<List<GrantedPermission>> ReadPermissionsAsync(string database)
    {
        const string Sql = """
            SELECT p.tenant_id::text, r.name, p.permission
              FROM identity.tenant_role_permissions p
              JOIN identity.tenant_roles r ON r.id = p.role_id
            """;

        var rows = new List<GrantedPermission>();
        await using var connection = new NpgsqlConnection(DatabaseConnection(database));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(Sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(new GrantedPermission(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2)));
        }

        return rows;
    }

    private static string[] Permissions(List<GrantedPermission> granted, Guid tenant, string role, string prefix) =>
        [.. granted
            .Where(row => row.TenantId == tenant && row.Role == role && row.Permission.StartsWith(prefix, StringComparison.Ordinal))
            .Select(row => row.Permission)
            .Order(StringComparer.Ordinal)];

    private IConfiguration Configuration(string migrationsConnectionString) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{ConnectionStringNames.Runtime}"] = postgres.AppConnectionString,
                [$"ConnectionStrings:{ConnectionStringNames.Migrations}"] = migrationsConnectionString,
            })
            .Build();

    private async Task<string> CreateDatabaseAsync(string? owner = null)
    {
        var database = $"erpcore_grant_{Guid.NewGuid():N}";
        var ownerClause = owner is null ? string.Empty : $" OWNER \"{owner}\"";
        await ExecuteAsync(postgres.MigrationsConnectionString, $"CREATE DATABASE \"{database}\"{ownerClause}");
        return database;
    }

    private async Task DropDatabaseAsync(string database)
    {
        // Only the pools this class opened to the throwaway database: clearing every pool would close connections other classes
        // are using. Any pool missed here holds connections the forced drop has already ended, and is never used again.
        foreach (var connectionString in _issued.Where(issued => issued.Database == database).Select(issued => issued.ConnectionString))
        {
            NpgsqlConnection.ClearPool(new NpgsqlConnection(connectionString));
        }

        await ExecuteAsync(postgres.MigrationsConnectionString, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
    }

    /// <summary>A throwaway login that may not bypass row-level security, as a least-privilege migrations role would be.</summary>
    private async Task<string> CreateRoleAsync()
    {
        var role = $"erpcore_grant_probe_{Guid.NewGuid():N}"[..32];
        await ExecuteAsync(postgres.MigrationsConnectionString, $"""
            CREATE ROLE {role} WITH LOGIN PASSWORD '{ProbePassword}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
            """);
        return role;
    }

    private async Task DropRoleAsync(string role) =>
        await ExecuteAsync(postgres.MigrationsConnectionString, $"DROP ROLE IF EXISTS {role}");

    private readonly System.Collections.Concurrent.ConcurrentBag<(string Database, string ConnectionString)> _issued = [];

    private string DatabaseConnection(string database, string? username = null)
    {
        var builder = new NpgsqlConnectionStringBuilder(postgres.MigrationsConnectionString) { Database = database };
        if (username is not null)
        {
            builder.Username = username;
            builder.Password = ProbePassword;
        }

        _issued.Add((database, builder.ConnectionString));
        return builder.ConnectionString;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<bool> ScalarBooleanAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct) is true;
    }

    private sealed record GrantedPermission(Guid TenantId, string Role, string Permission);

    [Migration(ProbeGrantId)]
    private sealed class ProbeGrant : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }
    }
}
