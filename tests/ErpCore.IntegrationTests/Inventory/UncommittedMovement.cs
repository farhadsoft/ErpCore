using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// A movement under a source key, inserted on an owner connection and left uncommitted. It takes neither the posting's source-key
/// lock nor a balance row, so a posting of the same key passes its "already posted?" check and is refused only by the unique
/// source-key index at its save, once this transaction commits: the last point a posting can be refused.
/// </summary>
internal sealed class UncommittedMovement : IAsyncDisposable
{
    private UncommittedMovement(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        Connection = connection;
        Transaction = transaction;
    }

    public NpgsqlConnection Connection { get; }

    public NpgsqlTransaction Transaction { get; }

    public static async Task<UncommittedMovement> InsertAsync(
        string migrationsConnectionString,
        Guid tenant,
        Guid warehouse,
        Guid product,
        string sourceKey,
        CancellationToken cancellationToken)
    {
        var connection = await TestDatabase.OpenOwnerConnectionAsync(migrationsConnectionString, cancellationToken);
        var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO inventory.stock_movements
                (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, quantity, unit_cost, total_cost, occurred_at,
                 source_key, created_by)
            VALUES (@id, @tenant, @document, 1, 'receipt', @warehouse, @product, 10, 10, 100, now(), @key, NULL)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenant);
        command.Parameters.AddWithValue("document", Guid.CreateVersion7());
        command.Parameters.AddWithValue("warehouse", warehouse);
        command.Parameters.AddWithValue("product", product);
        command.Parameters.AddWithValue("key", sourceKey);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return new UncommittedMovement(connection, transaction);
    }

    public async ValueTask DisposeAsync()
    {
        await Transaction.DisposeAsync();
        await Connection.DisposeAsync();
    }
}
