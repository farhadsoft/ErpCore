using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// A receipt cancel asks for the newest incoming movement of each product in the warehouse while it holds the supplier's lock
/// (ERPCO-982). Without an index in that order it reads every movement of those products, and the other cancels of the supplier wait.
/// The index must serve the runtime role: under forced row-level security only leakproof comparisons reach an index.
/// </summary>
public sealed class LastCostIndexTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Index = "ix_stock_movements_tenant_warehouse_product_incoming";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_index_holds_the_incoming_movements_newest_first()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

        var definition = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT indexdef FROM pg_indexes WHERE schemaname = 'inventory' AND indexname = '{Index}'",
            Ct));

        Assert.Contains(
            "(tenant_id, warehouse_id, product_id, occurred_at DESC, line_no DESC) WHERE (quantity > (0)::numeric)",
            definition,
            StringComparison.Ordinal);
        Assert.DoesNotContain("UNIQUE", definition, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_runtime_role_can_read_the_last_cost_from_the_index()
    {
        var tenant = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        // An empty table is read whole and sorted whatever its indexes; this asks what the planner can use.
        await TestDatabase.ExecuteAsync(app, "SET enable_seqscan = off; SET enable_sort = off", Ct);

        // Simpler than the program's own query (one product, cancelled documents not left out), with the same filter and order.
        // As there, the company comes from the row policy, not from the query.
        var plan = await TestDatabase.StringsAsync(
            app,
            $"""
            EXPLAIN SELECT unit_cost FROM inventory.stock_movements
             WHERE warehouse_id = '{Guid.CreateVersion7()}' AND product_id = '{Guid.CreateVersion7()}' AND quantity > 0.0 AND unit_cost >= 0.0
             ORDER BY occurred_at DESC, line_no DESC LIMIT 1
            """,
            Ct);

        Assert.Contains(plan, line => line.Contains(Index, StringComparison.Ordinal));
        Assert.Contains(
            plan,
            line => line.Contains("Index Cond:", StringComparison.Ordinal)
                && line.Contains("tenant_id", StringComparison.Ordinal)
                && line.Contains("product_id", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, line => line.Contains("Sort", StringComparison.Ordinal));
    }
}
