using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// A receipt cancel asks whether an entry was reversed (ERPCO-735). Without an index on the reversed entry that reads the company's
/// whole journal. The index must serve the runtime role: under forced row-level security only leakproof comparisons reach an index.
/// </summary>
public sealed class ReversalIndexTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_index_covers_the_reversed_entry_of_reversals_only()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

        var definition = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            "SELECT indexdef FROM pg_indexes WHERE schemaname = 'ledger' AND indexname = 'ix_journal_entries_reverses'",
            Ct));

        Assert.Contains("(tenant_id, reverses_entry_id) WHERE (reverses_entry_id IS NOT NULL)", definition, StringComparison.Ordinal);
        Assert.DoesNotContain("UNIQUE", definition, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_runtime_role_can_answer_was_it_reversed_from_the_index()
    {
        var tenant = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        // An empty table is read whole whatever its indexes; this asks what the planner can use.
        await TestDatabase.ExecuteAsync(app, "SET enable_seqscan = off", Ct);

        // As the program asks it: the company comes from the row policy, not from the query.
        var plan = await TestDatabase.StringsAsync(
            app,
            $"EXPLAIN SELECT 1 FROM ledger.journal_entries WHERE reverses_entry_id = '{Guid.CreateVersion7()}'",
            Ct);

        Assert.Contains(plan, line => line.Contains("ix_journal_entries_reverses", StringComparison.Ordinal));
        Assert.Contains(plan, line => line.Contains("Index Cond:", StringComparison.Ordinal) && line.Contains("reverses_entry_id", StringComparison.Ordinal));
    }
}
