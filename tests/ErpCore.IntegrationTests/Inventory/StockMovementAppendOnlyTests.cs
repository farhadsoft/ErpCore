using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// <c>inventory.stock_movements</c> is a journal: the runtime role may only read and append, and the trigger refuses UPDATE, DELETE and
/// TRUNCATE for every role, the table owner included. Both are proved against the migrated table, not a throwaway one.
/// </summary>
public sealed class StockMovementAppendOnlyTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_runtime_role_may_append_and_read_but_not_update_or_delete()
    {
        var tenant = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        await InsertAsync(app, tenant);

        foreach (var statement in new[]
                 {
                     "UPDATE inventory.stock_movements SET quantity = 5",
                     "DELETE FROM inventory.stock_movements",
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, statement, Ct));

            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
            Assert.Contains("permission denied for table", failure.MessageText, StringComparison.Ordinal);
        }

        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                app,
                $"SELECT count(*) FROM inventory.stock_movements WHERE tenant_id = '{tenant.Value}'",
                Ct));
    }

    [Fact]
    public async Task PreventMutation_refuses_update_and_delete_even_for_the_owner()
    {
        var tenant = TenantId.New();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await InsertAsync(owner, tenant);

        foreach (var (statement, operation) in new[]
                 {
                     ("UPDATE inventory.stock_movements SET quantity = 5", "UPDATE"),
                     ("DELETE FROM inventory.stock_movements", "DELETE"),
                     // A transfer receipt line references a movement, so a plain TRUNCATE is refused before any trigger runs;
                     // with CASCADE the movements' own trigger is the first to refuse.
                     ("TRUNCATE inventory.stock_movements CASCADE", "TRUNCATE"),
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(owner, statement, Ct));

            Assert.Equal(PostgresErrorCodes.RestrictViolation, failure.SqlState);
            Assert.Contains(
                $"inventory.stock_movements is append-only: {operation} is not allowed",
                failure.MessageText,
                StringComparison.Ordinal);
        }

        // The owner sees every row of the shared test database, so the count names this test's tenant.
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM inventory.stock_movements WHERE tenant_id = '{tenant.Value}'",
                Ct));
    }

    private static async Task InsertAsync(NpgsqlConnection connection, TenantId tenant)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO inventory.stock_movements
              (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, quantity, unit_cost, total_cost, occurred_at, source_key, created_by)
            VALUES (@id, @tenant, @document, 1, 'receipt', @warehouse, @product, 10, 10, 100, now(), NULL, NULL)
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("document", Guid.CreateVersion7());
        command.Parameters.AddWithValue("warehouse", Guid.CreateVersion7());
        command.Parameters.AddWithValue("product", Guid.CreateVersion7());
        await command.ExecuteNonQueryAsync(Ct);
    }
}
