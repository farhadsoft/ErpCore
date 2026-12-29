using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// <c>AddStockDocuments</c> on a database with movements (GH #772): every receipt, issue and transfer posted before gets one header
/// without a number, in its own company, as the migration role that bypasses row-level security; Sales movements and a count's
/// adjustments get none. Down refuses once a number has been issued.
/// </summary>
public sealed class StockDocumentMigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Before = "20261215000002_AddIdempotencySweepFunction";

    private const string BeforeReceiptCancel = "20261226030143_IndexStockMovementDocument";

    private const string BeforeOpening = "20261222131729_AddMovementDate";

    private const string BeforeStateParts = "20261224053627_AddStockStates";

    private const string BeforeSupplier = "20261224132351_AddGoodsStateParts";

    private const string BeforeTransferReceipts = "20261224150000_AddReceiptSupplier";

    private const string BeforeValues = "20261224230125_AddWarehouseKind";

    private const string BeforeCountValues = "20261225020124_AddStockCharacteristic";

    private const string BeforeTransitGuard = "20261225065032_AddIdempotencyKeyUser";

    private const string BeforeDrafts = "20261228054429_IndexStockMovementDate";

    private const string ProbePassword = "probe";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly System.Collections.Concurrent.ConcurrentBag<(string Database, string ConnectionString)> _issued = [];

    [Fact]
    public async Task Old_movements_get_one_header_per_document_in_their_own_company()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, Before, role);
            var first = Guid.CreateVersion7();
            var second = Guid.CreateVersion7();
            var main = Guid.CreateVersion7();
            var other = Guid.CreateVersion7();
            var receipt = Guid.CreateVersion7();
            var issue = Guid.CreateVersion7();
            var transfer = Guid.CreateVersion7();
            var sale = Guid.CreateVersion7();
            var count = Guid.CreateVersion7();
            var mixed = Guid.CreateVersion7();
            var foreignReceipt = Guid.CreateVersion7();
            var actor = Guid.CreateVersion7();
            await SeedAsync(
                database,
                actor,
                (first, receipt, "receipt", main, 5m, null),
                (first, issue, "issue", main, -1m, null),
                (first, transfer, "transfer", main, -2m, null),
                (first, transfer, "transfer", other, 2m, null),
                (first, sale, "issue", main, -1m, $"sales:invoice:{Guid.CreateVersion7()}"),
                (first, count, "count_adjustment", main, -1m, null),
                (first, mixed, "receipt", main, 1m, null),
                (first, mixed, "issue", other, -1m, null),
                (second, foreignReceipt, "receipt", other, 3m, null));

            await MigrateAsync(database, target: null, role);

            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            string[] expected =
            [
                $"{first}|{receipt}|receipt|{main}|",
                $"{first}|{issue}|issue|{main}|",
                $"{first}|{transfer}|transfer|{main}|{other}",
                $"{first}|{mixed}|legacy|{(string.CompareOrdinal(main.ToString(), other.ToString()) < 0 ? main : other)}|",
                $"{second}|{foreignReceipt}|receipt|{other}|",
            ];
            var headers = await TestDatabase.StringsAsync(
                owner,
                """
                SELECT tenant_id || '|' || id || '|' || kind || '|' || warehouse_id || '|' || coalesce(target_warehouse_id::text, '')
                  FROM inventory.stock_documents
                 WHERE status = 'posted' AND number IS NULL
                """,
                Ct);
            Assert.Equal(expected.Order(StringComparer.Ordinal), headers.Order(StringComparer.Ordinal));
            Assert.Equal(0L, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_documents WHERE id IN ('{sale}', '{count}')", Ct));

            // The date is the UTC date of the movements; who and when come from them, for the creation and for the posting.
            var record = await TestDatabase.StringsAsync(
                owner,
                """
                SELECT DISTINCT document_date || '|' || (posted_at AT TIME ZONE 'UTC') || '|' || posted_by || '|' || (created_at AT TIME ZONE 'UTC') || '|' || created_by
                  FROM inventory.stock_documents
                """,
                Ct);
            Assert.Equal([$"2026-12-01|2026-12-01 23:30:00|{actor}|2026-12-01 23:30:00|{actor}"], record);
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Down_refuses_once_a_number_was_issued()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            await using (var owner = new NpgsqlConnection(DatabaseConnection(database)))
            {
                await owner.OpenAsync(Ct);
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"""
                    INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, number, document_date, warehouse_id, deletion_marked, created_at, posted_at)
                    VALUES ('{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', 'receipt', 'posted', 'MD/2026/0001', DATE '2026-12-22', '{Guid.CreateVersion7()}', false, now(), now())
                    """,
                    Ct);
            }

            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, Before, role));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);

            await using var after = new NpgsqlConnection(DatabaseConnection(database));
            await after.OpenAsync(Ct);
            Assert.Equal(1L, await TestDatabase.CountAsync(after, "SELECT count(*) FROM inventory.stock_documents WHERE number = 'MD/2026/0001'", Ct));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Reverting_the_supplier_drops_its_columns_and_keeps_the_guard()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, number, document_date, warehouse_id, deletion_marked, created_at, posted_at, supplier_id, supplier_name, comment)
                VALUES ('{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', 'receipt', 'posted', 'MD/2026/0001', DATE '2026-12-22', '{Guid.CreateVersion7()}', false, now(), now(), '{Guid.CreateVersion7()}', 'Alfa MMC', 'note')
                """,
                Ct);

            await MigrateAsync(database, BeforeSupplier, role);

            Assert.Equal(
                0L,
                await TestDatabase.CountAsync(
                    owner,
                    "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'inventory' AND table_name = 'stock_documents' AND column_name LIKE 'supplier%'",
                    Ct));

            // The guard before the supplier: the comment is free again, the number is not. One that still named the columns would fail on both.
            await TestDatabase.ExecuteAsync(owner, "UPDATE inventory.stock_documents SET comment = 'other'", Ct);
            var refused = await Assert.ThrowsAsync<PostgresException>(
                () => TestDatabase.ExecuteAsync(owner, "UPDATE inventory.stock_documents SET number = 'MD/2026/0002'", Ct));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);

            await MigrateAsync(database, target: null, role);
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Reverting_the_transit_guard_puts_the_earlier_guard_back()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, number, document_date, warehouse_id, target_warehouse_id, deletion_marked, created_at, posted_at)
                VALUES ('{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', 'transfer', 'posted', 'YR/2026/0001', DATE '2026-12-25', '{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', false, now(), now())
                """,
                Ct);

            await MigrateAsync(database, BeforeTransitGuard, role);

            // The earlier guard: the mark is free, the number is not.
            await TestDatabase.ExecuteAsync(owner, "UPDATE inventory.stock_documents SET transit_state = 'open'", Ct);
            var number = await Assert.ThrowsAsync<PostgresException>(
                () => TestDatabase.ExecuteAsync(owner, "UPDATE inventory.stock_documents SET number = 'YR/2026/0002'", Ct));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, number.SqlState);

            await MigrateAsync(database, target: null, role);

            var mark = await Assert.ThrowsAsync<PostgresException>(
                () => TestDatabase.ExecuteAsync(owner, "UPDATE inventory.stock_documents SET transit_state = NULL", Ct));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, mark.SqlState);
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Receipt_cancel_cannot_be_reverted_while_a_cancelled_receipt_exists_and_goes_back_once_none_is_left()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            var tenant = Guid.CreateVersion7();
            var receipt = Guid.CreateVersion7();
            await using (var owner = new NpgsqlConnection(DatabaseConnection(database)))
            {
                await owner.OpenAsync(Ct);
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"""
                    INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, number, document_date, warehouse_id, deletion_marked, created_at, posted_at, cancelled_at, cancelled_by, reversal_document_id, cancel_reason)
                    VALUES ('{receipt}', '{tenant}', 'receipt', 'posted', 'IR/2026/0001', DATE '2026-12-22', '{Guid.CreateVersion7()}', false, now(), now(), now(), '{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', 'Wrong supplier')
                    """,
                    Ct);
            }

            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, BeforeReceiptCancel, role));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
            Assert.Contains("AddReceiptCancel", refused.MessageText, StringComparison.Ordinal);

            await using var after = new NpgsqlConnection(DatabaseConnection(database));
            await after.OpenAsync(Ct);
            Assert.Equal(1L, await TestDatabase.CountAsync(after, "SELECT count(*) FROM inventory.stock_documents WHERE kind = 'receipt' AND cancelled_at IS NOT NULL", Ct));
            Assert.Equal(1L, await TestDatabase.CountAsync(after, "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'inventory' AND table_name = 'stock_documents' AND column_name = 'cancel_reason'", Ct));

            // With none left it goes back (the column is gone), and forward again.
            await TestDatabase.ExecuteAsync(after, "SET session_replication_role = replica", Ct);
            await TestDatabase.ExecuteAsync(after, "DELETE FROM inventory.stock_documents", Ct);
            await MigrateAsync(database, BeforeReceiptCancel, role);
            const string guardsReason =
                "SELECT count(*) FROM pg_proc WHERE proname = 'guard_stock_documents' AND pronamespace = 'inventory'::regnamespace AND prosrc LIKE '%cancel_reason%'";
            Assert.Equal(0L, await TestDatabase.CountAsync(after, guardsReason, Ct));
            Assert.Equal(0L, await TestDatabase.CountAsync(after, "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'inventory' AND table_name = 'stock_documents' AND column_name = 'cancel_reason'", Ct));
            await MigrateAsync(database, target: null, role);
            Assert.Equal(1L, await TestDatabase.CountAsync(after, guardsReason, Ct));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Opening_stock_cannot_be_reverted_while_an_opening_exists()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            await using (var owner = new NpgsqlConnection(DatabaseConnection(database)))
            {
                await owner.OpenAsync(Ct);
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"""
                    INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, number, document_date, warehouse_id, deletion_marked, created_at, posted_at)
                    VALUES ('{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', 'opening', 'posted', 'IQ/2026/0001', DATE '2026-12-22', '{Guid.CreateVersion7()}', false, now(), now())
                    """,
                    Ct);
            }

            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, BeforeOpening, role));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);

            await using var after = new NpgsqlConnection(DatabaseConnection(database));
            await after.OpenAsync(Ct);
            Assert.Equal(1L, await TestDatabase.CountAsync(after, "SELECT count(*) FROM inventory.stock_documents WHERE kind = 'opening'", Ct));

            // With none left it goes back, and forward again.
            await TestDatabase.ExecuteAsync(after, "SET session_replication_role = replica", Ct);
            await TestDatabase.ExecuteAsync(after, "DELETE FROM inventory.stock_documents", Ct);
            await MigrateAsync(database, BeforeOpening, role);
            await MigrateAsync(database, target: null, role);
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Goods_states_cannot_be_reverted_while_stock_is_in_another_state_than_New()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            var tenant = Guid.CreateVersion7();
            await using var after = new NpgsqlConnection(DatabaseConnection(database));
            await after.OpenAsync(Ct);
            foreach (var state in (Guid[])[tenant, Guid.CreateVersion7()])
            {
                await TestDatabase.ExecuteAsync(
                    after,
                    "INSERT INTO inventory.stock_balance_parts (id, tenant_id, warehouse_id, product_id, state_id, quantity) "
                    + $"VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{tenant}', '{tenant}', '{state}', 1)",
                    Ct);
            }

            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, BeforeStateParts, role));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
            Assert.Equal(2L, await TestDatabase.CountAsync(after, "SELECT count(*) FROM inventory.stock_balance_parts", Ct));

            // With only New left it goes back, and forward again.
            await TestDatabase.ExecuteAsync(after, "DELETE FROM inventory.stock_balance_parts WHERE state_id <> tenant_id", Ct);
            await MigrateAsync(database, BeforeStateParts, role);
            await MigrateAsync(database, target: null, role);
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Theory]
    [InlineData("open")]
    [InlineData("received")]
    public async Task Transfer_receipts_cannot_be_reverted_while_goods_are_on_the_way_or_were_received(string state)
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            var tenant = Guid.CreateVersion7();
            var document = Guid.CreateVersion7();
            await using (var owner = new NpgsqlConnection(DatabaseConnection(database)))
            {
                await owner.OpenAsync(Ct);
                var transit = state == "open" ? "open" : "closed";
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"""
                    INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, document_date, warehouse_id, target_warehouse_id, transit_state, deletion_marked, created_at, posted_at)
                    VALUES ('{document}', '{tenant}', 'transfer', 'posted', DATE '2026-12-22', '{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', '{transit}', false, now(), now())
                    """,
                    Ct);
                if (state == "received")
                {
                    await TestDatabase.ExecuteAsync(
                        owner,
                        $"""
                        INSERT INTO inventory.stock_transfer_receipts (id, tenant_id, document_id, kind, receipt_date, recorded_at, employee_id, employee_name)
                        VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{document}', 'received', DATE '2026-12-22', now(), '{Guid.CreateVersion7()}', 'Clerk')
                        """,
                        Ct);
                }
            }

            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, BeforeTransferReceipts, role));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Transfer_receipts_revert_and_apply_again_on_a_database_with_no_goods_on_the_way()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            await MigrateAsync(database, BeforeTransferReceipts, role);
            await MigrateAsync(database, target: null, role);
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Drafts_cannot_be_reverted_while_one_is_saved()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            // An unused database goes back and forward again.
            await MigrateAsync(database, BeforeDrafts, role);
            await MigrateAsync(database, target: null, role);

            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            await TestDatabase.ExecuteAsync(owner, "SET session_replication_role = replica", Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                "INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, document_date, warehouse_id, deletion_marked, created_at) "
                    + $"VALUES ('{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', 'receipt', 'draft', DATE '2026-12-28', '{Guid.CreateVersion7()}', true, now())",
                Ct);

            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, BeforeDrafts, role));

            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
            Assert.Equal(1L, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM inventory.stock_documents WHERE version = 1", Ct));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Theory]
    [InlineData("part")]
    [InlineData("movement")]
    public async Task Values_cannot_be_reverted_while_stock_is_kept_by_one(string holder)
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            // An unused database goes back and forward again.
            await MigrateAsync(database, BeforeValues, role);
            await MigrateAsync(database, target: null, role);

            var tenant = Guid.CreateVersion7();
            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            await TestDatabase.ExecuteAsync(owner, "SET session_replication_role = replica", Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                holder == "part"
                    ? "INSERT INTO inventory.stock_balance_parts (id, tenant_id, warehouse_id, product_id, state_id, characteristic_id, quantity) "
                        + $"VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{tenant}', '{tenant}', '{tenant}', '{Guid.CreateVersion7()}', 0)"
                    : "INSERT INTO inventory.stock_movements (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, characteristic_id, quantity, unit_cost, total_cost, occurred_at, created_by) "
                        + $"VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{tenant}', 1, 'receipt', '{tenant}', '{tenant}', '{Guid.CreateVersion7()}', 1, 1, 1, now(), '{tenant}')",
                Ct);

            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, BeforeValues, role));

            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
            Assert.Equal(
                1L,
                await TestDatabase.CountAsync(
                    owner,
                    "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'inventory' AND table_name = 'stock_balance_parts' AND column_name = 'characteristic_id'",
                    Ct));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Count_values_cannot_be_reverted_while_a_count_names_one()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            // An unused database goes back and forward again.
            await MigrateAsync(database, BeforeCountValues, role);
            await MigrateAsync(database, target: null, role);

            var tenant = Guid.CreateVersion7();
            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            await TestDatabase.ExecuteAsync(owner, "SET session_replication_role = replica", Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                "INSERT INTO inventory.stock_count_lines (id, tenant_id, stock_count_id, product_id, characteristic_id, counted_quantity) "
                    + $"VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{tenant}', '{tenant}', '{Guid.CreateVersion7()}', 1)",
                Ct);

            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, BeforeCountValues, role));

            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
            Assert.Equal(
                1L,
                await TestDatabase.CountAsync(
                    owner,
                    "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'inventory' AND table_name = 'stock_count_lines' AND column_name = 'characteristic_id'",
                    Ct));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    private async Task MigrateAsync(string database, string? target, string username)
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>();
        options.UseErpPostgres(DatabaseConnection(database, username), typeof(InventoryDbContext));

        await using var context = new InventoryDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    /// <summary>Movement rows through the superuser with triggers switched off: the products and warehouses need not exist.</summary>
    private async Task SeedAsync(
        string database,
        Guid actor,
        params (Guid Tenant, Guid Document, string Kind, Guid Warehouse, decimal Quantity, string? SourceKey)[] rows)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnection(database));
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(connection, "SET LOCAL session_replication_role = replica", Ct);
        var line = 0;
        foreach (var (tenant, document, kind, warehouse, quantity, sourceKey) in rows)
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO inventory.stock_movements
                  (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, quantity, unit_cost, total_cost, occurred_at, source_key, created_by)
                VALUES (@id, @tenant, @document, @line, @kind, @warehouse, @product, @quantity, 1, @quantity, TIMESTAMPTZ '2026-12-01 23:30:00+00', @key, @actor)
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("id", Guid.CreateVersion7());
            command.Parameters.AddWithValue("tenant", tenant);
            command.Parameters.AddWithValue("document", document);
            command.Parameters.AddWithValue("line", ++line);
            command.Parameters.AddWithValue("kind", kind);
            command.Parameters.AddWithValue("warehouse", warehouse);
            command.Parameters.AddWithValue("product", Guid.CreateVersion7());
            command.Parameters.AddWithValue("quantity", quantity);
            command.Parameters.AddWithValue("key", (object?)sourceKey ?? DBNull.Value);
            command.Parameters.AddWithValue("actor", actor);
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private async Task<string> CreateDatabaseAsync(string owner)
    {
        var database = $"erpcore_stockdocs_{Guid.NewGuid():N}";
        await ExecuteAsync(postgres.MigrationsConnectionString, $"CREATE DATABASE \"{database}\" OWNER \"{owner}\"");
        return database;
    }

    private async Task DropDatabaseAsync(string database)
    {
        foreach (var connectionString in _issued.Where(issued => issued.Database == database).Select(issued => issued.ConnectionString))
        {
            NpgsqlConnection.ClearPool(new NpgsqlConnection(connectionString));
        }

        await ExecuteAsync(postgres.MigrationsConnectionString, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
    }

    /// <summary>
    /// The production shape of the migrations role: the owner, bypassing row-level security, but not a superuser, allowed to act as the
    /// idempotency sweeper that <c>AddIdempotencySweepFunction</c> hands its function to.
    /// </summary>
    private async Task<string> CreateRoleAsync()
    {
        var role = $"erpcore_stockdocs_owner_{Guid.NewGuid():N}"[..32];
        await ExecuteAsync(postgres.MigrationsConnectionString, $"""
            CREATE ROLE {role} WITH LOGIN PASSWORD '{ProbePassword}' NOSUPERUSER BYPASSRLS NOCREATEDB NOCREATEROLE;
            GRANT erpcore_idempotency_sweeper TO {role} WITH SET TRUE, INHERIT FALSE;
            """);
        return role;
    }

    private async Task DropRoleAsync(string role) =>
        await ExecuteAsync(postgres.MigrationsConnectionString, $"DROP ROLE IF EXISTS {role}");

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
}
