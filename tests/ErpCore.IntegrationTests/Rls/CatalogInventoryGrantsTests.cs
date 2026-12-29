using Npgsql;

namespace ErpCore.IntegrationTests.Rls;

/// <summary>
/// The runtime role's privileges on every catalog and inventory table (GH #32, item 6), read from the migrated database with
/// <c>has_table_privilege</c>. A table whose rows are deactivated, never deleted, has no DELETE; no table grants TRUNCATE,
/// REFERENCES or TRIGGER. A widened or narrowed grant in a migration fails here by name.
/// </summary>
public sealed class CatalogInventoryGrantsTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string NoDelete = "INSERT,SELECT,UPDATE";

    private const string ReadWrite = "DELETE,INSERT,SELECT,UPDATE";

    private static readonly string[] AllPrivileges = ["SELECT", "INSERT", "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER"];

    /// <summary>The set each table's migration grants: <c>TablePrivileges.NoDelete</c> or <c>TablePrivileges.ReadWrite</c>.</summary>
    private static readonly (string Table, string Privileges)[] Expected =
    [
        ("catalog.products", NoDelete),
        ("catalog.product_characteristics", NoDelete),
        ("catalog.price_lists", NoDelete),
        ("catalog.product_barcodes", ReadWrite),
        ("catalog.price_list_items", ReadWrite),
        ("catalog.product_card_prices", "INSERT,SELECT"),
        ("inventory.warehouses", NoDelete),
        ("inventory.stock_balances", NoDelete),
        ("inventory.settings", NoDelete),
        ("inventory.stock_counts", NoDelete),
        ("inventory.stock_count_lines", ReadWrite),
        ("inventory.stock_document_draft_lines", ReadWrite),
        ("inventory.stock_states", NoDelete),
    ];

    [Fact]
    public async Task The_runtime_role_holds_exactly_the_granted_privileges_on_each_catalog_and_inventory_table()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);

        var actual = new List<(string Table, string Privileges)>();
        foreach (var (table, _) in Expected)
        {
            actual.Add((table, await PrivilegesAsync(owner, table, cancellationToken)));
        }

        Assert.Equal(Expected, actual);
    }

    private static async Task<string> PrivilegesAsync(NpgsqlConnection owner, string table, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT string_agg(p, ',' ORDER BY p) FROM unnest(@all) AS p WHERE has_table_privilege(@role::name, @table, p)",
            owner);
        command.Parameters.AddWithValue("all", AllPrivileges);
        command.Parameters.AddWithValue("role", PostgresFixture.AppRole);
        command.Parameters.AddWithValue("table", table);
        return await command.ExecuteScalarAsync(cancellationToken) as string ?? string.Empty;
    }
}
