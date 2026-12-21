using Npgsql;

namespace ErpCore.IntegrationTests;

/// <summary>
/// Every module context owns its EF migrations history table, under <c>public</c>, named after the module. Sharing one
/// table across modules would make each context believe the other's migrations were applied to its schema.
/// </summary>
public sealed class MigrationsHistoryTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Each_module_context_has_its_own_history_table_in_public()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await connection.OpenAsync(cancellationToken);

        // The fixture migrates every module; Audit, Identity, Metadata, Numbering and Parties are the contexts that have migrations so far.
        await using (var command = new NpgsqlCommand(
            """
            SELECT table_schema || '.' || table_name
            FROM information_schema.tables
            WHERE table_name LIKE '\_\_ef%' ESCAPE '\' OR table_name = '__EFMigrationsHistory'
            ORDER BY 1
            """,
            connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            var tables = new List<string>();
            while (await reader.ReadAsync(cancellationToken))
            {
                tables.Add(reader.GetString(0));
            }

            // Sorted: the assertion is which history tables exist, and the SQL already orders by name.
            Assert.Equal(
                [
                    "public.__ef_history_audit", "public.__ef_history_catalog", "public.__ef_history_identity",
                    "public.__ef_history_inventory", "public.__ef_history_ledger", "public.__ef_history_metadata",
                    "public.__ef_history_numbering", "public.__ef_history_parties", "public.__ef_history_payments",
                    "public.__ef_history_sales",
                ],
                tables.Order(StringComparer.Ordinal));
        }

        await using var count = new NpgsqlCommand("SELECT count(*) FROM public.__ef_history_numbering", connection);
        Assert.True((long)(await count.ExecuteScalarAsync(cancellationToken))! > 0);
    }
}
