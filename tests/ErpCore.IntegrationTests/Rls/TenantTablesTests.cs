using ErpCore.SharedKernel;
using Npgsql;
using NpgsqlTypes;

namespace ErpCore.IntegrationTests.Rls;

/// <summary>
/// One test for every tenant-owned table the migrations create. The tables are found in the catalog by their
/// <c>tenant_id</c> column, so a new module's table is covered the day its migration lands. Each one must isolate tenants (a
/// tenant sees only its own rows, no tenant sees none) and must refuse a row written for another tenant (<c>WITH CHECK</c>).
/// The fixture migrates every module, so this runs against the tables the host would create.
/// </summary>
public sealed class TenantTablesTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    /// <summary>
    /// Tables that carry a <c>tenant_id</c> but are deliberately not under row security, each with its reason. The list is exact:
    /// <see cref="PolicyLessTablesTests"/> fails on any table without row security that is not named here, so an exemption is a
    /// reviewed edit of this list, never a silent gap.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> NotUnderRowSecurity = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["identity.bff_sessions"] = "the host's server-side sessions (GH #6): a row is read from the cookie before any company is known, "
            + "so tenant_id is the session's current company, not an owner; reached only by the hash of a random 256-bit id",
    };

    /// <summary>
    /// Columns whose CHECK allows only certain values, with one allowed value each; every other column gets a random value of its type.
    /// A draft stock document needs no number, so its row passes the draft-number check too.
    /// </summary>
    private static readonly Dictionary<string, object> CheckedValues = new Dictionary<string, object>(StringComparer.Ordinal)
    {
        ["catalog.price_setting_documents.status"] = "draft",
        ["catalog.price_setting_lists.position"] = 1,
        ["inventory.stock_documents.kind"] = "receipt",
        ["inventory.stock_documents.status"] = "draft",
        // A line with no sent movement, which only an "extra" may be, is what the required columns alone make.
        ["inventory.stock_transfer_receipt_lines.outcome"] = "extra",
        ["inventory.stock_transfer_receipts.kind"] = "received",
        ["numbering.number_series.year"] = 2026,
        ["numbering.series_formats.digits"] = (short)5,
        ["numbering.series_formats.year_part"] = (short)0,
        // A use names one source, an order or an old advance, and both columns are nullable (ck_advance_applications_source).
        ["payments.advance_applications.order_id"] = new Guid("0193f0a0-0000-7000-8000-000000001076"),
        // A debt or an advance is older than the day it is booked on, which today's date for both is not.
        ["payments.customer_opening_debts.document_date"] = new DateOnly(2000, 1, 1),
        ["payments.customer_opening_advances.document_date"] = new DateOnly(2000, 1, 1),
        ["payments.expense_articles.code"] = "other",
        ["payments.money_openings.method"] = "cash",
        ["payments.money_out.category"] = "other",
        ["payments.money_out.kind"] = "expense",
        ["payments.money_out.method"] = "cash",
        ["payments.order_advances.kind"] = "received",
        // Its money is of an order here, so it names the order and the order's shop (ck_order_advances_source, ck_order_advances_shop).
        ["payments.order_advances.order_id"] = new Guid("0193f0a0-0000-7000-8000-000000001076"),
        ["payments.order_advances.order_warehouse_id"] = new Guid("0193f0a0-0000-7000-8000-000000001077"),
        ["payments.order_advances.method"] = "cash",
        // A payment names one target, an invoice or an old debt, and both columns are nullable (ck_payments_target).
        ["payments.payments.invoice_id"] = new Guid("0193f0a0-0000-7000-8000-000000000683"),
        ["payments.refunds.method"] = "cash",
    };

    [Fact]
    public async Task Every_tenant_owned_table_isolates_tenants_and_refuses_rows_for_another_tenant()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        var tables = await TenantTablesAsync(owner, cancellationToken);

        // Non-vacuity: Numbering's series table at least. An empty catalog result would make the check below meaningless.
        Assert.NotEmpty(tables);

        var problems = new List<string>();
        foreach (var table in tables)
        {
            problems.AddRange(await CheckAsync(owner, table, cancellationToken));
        }

        Assert.Empty(problems);
    }

    private static async Task<List<TenantTable>> TenantTablesAsync(NpgsqlConnection owner, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT n.nspname, c.relname, c.relrowsecurity, c.relforcerowsecurity
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r', 'p')
              AND n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema'
              AND EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped)
            ORDER BY n.nspname, c.relname
            """,
            owner);
        var tables = new List<TenantTable>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add(new TenantTable(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2) && reader.GetBoolean(3)));
        }

        return [.. tables.Where(table => !NotUnderRowSecurity.ContainsKey(table.ToString()))];
    }

    private async Task<List<string>> CheckAsync(NpgsqlConnection owner, TenantTable table, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        if (!table.RowSecurityForced)
        {
            problems.Add($"{table}: row-level security is not enabled and forced (RlsSql.EnableFor)");
        }

        // The refuse-a-foreign-row probe below can be satisfied by a stricter guard instead of the policy (sales), so the policy
        // itself is pinned in the catalog: every tenant-owned table needs a policy that covers INSERT.
        if (!await HasInsertPolicyAsync(owner, table, cancellationToken))
        {
            problems.Add($"{table}: pg_policies has no policy covering INSERT");
        }

        var columns = await RequiredColumnsAsync(owner, table, cancellationToken);
        var (tenantA, tenantB) = (TenantId.New(), TenantId.New());
        await SeedAsync(owner, table, columns, tenantA, cancellationToken);
        await SeedAsync(owner, table, columns, tenantB, cancellationToken);

        try
        {
            await using var asA = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenantA, cancellationToken);
            var seenByA = await TenantIdsAsync(asA, table, cancellationToken);
            if (seenByA.Count == 0 || seenByA.Any(id => id != tenantA.Value))
            {
                problems.Add($"{table}: tenant A sees {seenByA.Distinct().Count()} tenant(s) in {seenByA.Count} row(s); expected only its own");
            }

            await using var asNobody = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant: null, cancellationToken);
            var seenByNobody = await TenantIdsAsync(asNobody, table, cancellationToken);
            if (seenByNobody.Count != 0)
            {
                problems.Add($"{table}: {seenByNobody.Count} row(s) are visible with no tenant set; expected none");
            }

            // A table the runtime role may not insert into has no write path to protect.
            if (await AppRoleMayInsertAsync(owner, table, cancellationToken))
            {
                var failure = await TryInsertAsync(asA, table, columns, tenantB, cancellationToken);
                if (failure is null)
                {
                    problems.Add($"{table}: tenant A inserted a row for tenant B; WITH CHECK is missing or wrong");
                }
                else if (failure.SqlState == "23001"
                    && failure.MessageText.Contains("sales.document_immutable", StringComparison.Ordinal))
                {
                    // A stricter database guard (posted-document immutability) refused the row before the policy was evaluated.
                    // The row is still refused; the policy's own refusal is covered on the tables without such a guard.
                }
                else if (failure.SqlState == "23001"
                    && failure.MessageText.Contains("catalog.price_setting_immutable", StringComparison.Ordinal))
                {
                }
                else if (failure.SqlState != PostgresErrorCodes.InsufficientPrivilege
                    || !failure.MessageText.Contains("row-level security", StringComparison.Ordinal))
                {
                    problems.Add($"{table}: inserting a row for tenant B failed, but not on the policy: {failure.SqlState} {failure.MessageText}");
                }
            }
        }
        catch (PostgresException failure)
        {
            problems.Add($"{table}: the runtime role could not be checked: {failure.SqlState} {failure.MessageText}");
        }

        return problems;
    }

    private static async Task<bool> HasInsertPolicyAsync(NpgsqlConnection owner, TenantTable table, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM pg_policies
            WHERE schemaname = @schema AND tablename = @table AND cmd IN ('ALL', 'INSERT')
            """,
            owner);
        command.Parameters.AddWithValue("schema", table.Schema);
        command.Parameters.AddWithValue("table", table.Name);
        return (long) (await command.ExecuteScalarAsync(cancellationToken))! > 0;
    }

    /// <summary>The columns a row needs a value for: NOT NULL, no default, not generated; and a nullable one a CHECK asks for.</summary>
    private static async Task<List<Column>> RequiredColumnsAsync(NpgsqlConnection owner, TenantTable table, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT column_name, udt_name, character_maximum_length
            FROM information_schema.columns
            WHERE table_schema = @schema AND table_name = @table
              AND (is_nullable = 'NO' OR column_name = ANY(@checked))
              AND column_default IS NULL AND is_generated = 'NEVER' AND is_identity = 'NO'
            ORDER BY ordinal_position
            """,
            owner);
        command.Parameters.AddWithValue("schema", table.Schema);
        command.Parameters.AddWithValue("table", table.Name);
        command.Parameters.AddWithValue(
            "checked",
            CheckedValues.Keys.Where(key => key.StartsWith($"{table}.", StringComparison.Ordinal)).Select(key => key[(key.LastIndexOf('.') + 1)..]).ToArray());
        var columns = new List<Column>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(new Column(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetInt32(2)));
        }

        return columns;
    }

    private static async Task<bool> AppRoleMayInsertAsync(NpgsqlConnection owner, TenantTable table, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT has_table_privilege(@role::name, @table, 'INSERT')", owner);
        command.Parameters.AddWithValue("role", PostgresFixture.AppRole);
        command.Parameters.AddWithValue("table", table.Qualified);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// Seeds through the owner connection (a superuser, so row-level security does not apply) with foreign keys switched off:
    /// a table may reference another tenant-owned table, and the parent row is not this test's business.
    /// </summary>
    private static async Task SeedAsync(NpgsqlConnection owner, TenantTable table, List<Column> columns, TenantId tenant, CancellationToken cancellationToken)
    {
        await using var transaction = await owner.BeginTransactionAsync(cancellationToken);
        await TestDatabase.ExecuteAsync(owner, "SET LOCAL session_replication_role = replica", cancellationToken);
        await InsertAsync(owner, table, columns, tenant, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<PostgresException?> TryInsertAsync(
        NpgsqlConnection connection,
        TenantTable table,
        List<Column> columns,
        TenantId tenant,
        CancellationToken cancellationToken)
    {
        try
        {
            await InsertAsync(connection, table, columns, tenant, cancellationToken);
            return null;
        }
        catch (PostgresException failure)
        {
            return failure;
        }
    }

    private static async Task InsertAsync(NpgsqlConnection connection, TenantTable table, List<Column> columns, TenantId tenant, CancellationToken cancellationToken)
    {
        var names = string.Join(", ", columns.Select(column => $"\"{column.Name}\""));
        var parameters = string.Join(", ", columns.Select((_, index) => $"@p{index}"));
        await using var command = new NpgsqlCommand($"INSERT INTO {table.Qualified} ({names}) VALUES ({parameters})", connection);
        for (var index = 0; index < columns.Count; index++)
        {
            command.Parameters.Add(ValueFor(table, columns[index], tenant, $"p{index}"));
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<List<Guid>> TenantIdsAsync(NpgsqlConnection connection, TenantTable table, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT tenant_id FROM {table.Qualified}", connection);
        var ids = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    private static NpgsqlParameter ValueFor(TenantTable table, Column column, TenantId tenant, string name) =>
        column.Name == "tenant_id" ? new NpgsqlParameter(name, tenant.Value)
        : CheckedValues.TryGetValue($"{table}.{column.Name}", out var allowed) ? new NpgsqlParameter(name, allowed)
        : column.Type switch
        {
            "uuid" => new NpgsqlParameter(name, Guid.NewGuid()),
            "varchar" or "text" or "bpchar" => new NpgsqlParameter(name, Guid.NewGuid().ToString("N")[..Math.Min(column.MaxLength ?? 32, 32)]),
            "int2" or "int4" or "int8" => new NpgsqlParameter(name, Random.Shared.Next(1, 30000)),
            "numeric" or "float4" or "float8" => new NpgsqlParameter(name, 1m),
            "bool" => new NpgsqlParameter(name, false),
            "date" => new NpgsqlParameter(name, DateOnly.FromDateTime(DateTime.UtcNow)),
            "timestamptz" => new NpgsqlParameter(name, DateTime.UtcNow),
            "timestamp" => new NpgsqlParameter(name, DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)),
            "json" => new NpgsqlParameter(name, NpgsqlDbType.Json) { Value = "{}" },
            "jsonb" => new NpgsqlParameter(name, NpgsqlDbType.Jsonb) { Value = "{}" },
            "bytea" => new NpgsqlParameter(name, Array.Empty<byte>()),
            _ => throw new NotSupportedException(
                $"{table}.{column.Name} is a '{column.Type}' column; teach {nameof(TenantTablesTests)}.{nameof(ValueFor)} to generate a value for it."),
        };

    private sealed record TenantTable(string Schema, string Name, bool RowSecurityForced)
    {
        public string Qualified => $"\"{Schema}\".\"{Name}\"";

        public override string ToString() => $"{Schema}.{Name}";
    }

    private sealed record Column(string Name, string Type, int? MaxLength);
}
