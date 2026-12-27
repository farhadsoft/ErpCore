using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// What <c>payments.money_out</c> refuses by itself, whatever the service does: a row is taken back once, by a row of the same company,
/// number, currency and method for exactly the opposite amount, and an expense has a category and no receiving shop or supplier. Written
/// as the runtime role.
/// </summary>
public sealed class MoneyOutDatabaseTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private readonly TenantId _tenant = TenantId.New();

    private readonly Guid _expense = Guid.CreateVersion7();

    private NpgsqlConnection _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        await AddArticlesAsync(_app, _tenant);
        await InsertAsync(_app, _tenant, ("id", $"'{_expense}'"));
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public async Task A_row_is_undone_once_and_a_second_undo_is_refused()
    {
        await InsertAsync(_app, _tenant, Undo());

        await RefusedAsync(PostgresErrorCodes.UniqueViolation, "ux_money_out_one_reversal", Undo());
    }

    [Theory]
    [InlineData("number", "'XR/2026/0002'")]
    [InlineData("currency", "'EUR'")]
    [InlineData("method", "'bank'")]
    [InlineData("amount", "-99.99")]
    [InlineData("reverses_id", "gen_random_uuid()")]
    public async Task An_undo_that_differs_from_its_original_is_refused(string column, string value) =>
        await RefusedAsync(PostgresErrorCodes.ForeignKeyViolation, "fk_money_out_reverses", [.. Undo(), (column, value)]);

    [Fact]
    public async Task An_undo_of_another_companys_row_is_refused()
    {
        var stranger = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, stranger, Ct);
        await AddArticlesAsync(app, stranger);

        await RefusedAsync(app, stranger, PostgresErrorCodes.ForeignKeyViolation, "fk_money_out_reverses", Undo());
    }

    [Theory]
    [InlineData(true, "amount", "100.00")]
    [InlineData(true, "reason", "NULL")]
    [InlineData(true, "reason", "'   '")]
    [InlineData(true, "reason", "E'a\\nb'")]
    [InlineData(false, "amount", "0")]
    [InlineData(false, "amount", "-100.00")]
    [InlineData(false, "reason", "'Typed twice'")]
    public async Task A_row_is_negative_exactly_when_it_is_an_undo_with_a_reason(bool undo, string column, string value) =>
        await RefusedAsync(PostgresErrorCodes.CheckViolation, "ck_money_out_reversal", [.. undo ? Undo() : [], (column, value)]);

    [Theory]
    [InlineData("ck_money_out_kind", "kind", "'gift'")]
    [InlineData("ck_money_out_method", "method", "'card'")]
    [InlineData("ck_money_out_expense", "category", "NULL")]
    [InlineData("ck_money_out_expense", "category", "'food'")]
    [InlineData("ck_money_out_expense", "category_name", "'Rent'")]
    [InlineData("ck_money_out_names", "warehouse_id", "gen_random_uuid()")]
    [InlineData("ck_money_out_names", "warehouse_name", "'Shop'")]
    [InlineData("ck_money_out_comment", "comment", "'  '")]
    [InlineData("ck_money_out_comment", "comment", "E'a\\tb'")]
    public async Task A_value_outside_the_rules_is_refused(string constraint, string column, string value) =>
        await RefusedAsync(PostgresErrorCodes.CheckViolation, constraint, (column, value));

    [Theory]
    [InlineData("target_warehouse")]
    [InlineData("supplier")]
    public async Task An_expense_names_neither_a_receiving_shop_nor_a_supplier(string column) =>
        await RefusedAsync(
            PostgresErrorCodes.CheckViolation, "ck_money_out_expense", ($"{column}_id", "gen_random_uuid()"), ($"{column}_name", "'Name'"));

    /// <summary>Each row differs from an accepted transfer or an accepted record of the owner's money in one thing.</summary>
    [Theory]
    [InlineData("ck_money_out_transfer", "transfer", "target_method", "NULL")]
    [InlineData("ck_money_out_transfer", "transfer", "target_method", "'card'")]
    [InlineData("ck_money_out_transfer", "transfer", "method", "'bank'")]
    [InlineData("ck_money_out_transfer", "owner_in", "target_method", "'bank'")]
    [InlineData("ck_money_out_transfer", "expense", "target_method", "'bank'")]
    [InlineData("ck_money_out_move", "transfer", "category", "'other'")]
    [InlineData("ck_money_out_move", "owner_out", "category", "'other'")]
    [InlineData("ck_money_out_move", "supplier", "category", "'other'")]
    [InlineData("ck_money_out_transfer", "supplier", "target_method", "'bank'")]
    [InlineData("ck_money_out_names", "supplier", "supplier_name", "NULL")]
    public async Task A_move_outside_the_rules_is_refused(string constraint, string kind, string column, string value)
    {
        var move = Move(kind);
        if (kind != "expense")
        {
            await InsertAsync(_app, _tenant, move);
        }

        await RefusedAsync(PostgresErrorCodes.CheckViolation, constraint, [.. move.Where(change => change.Column != "number"), (column, value)]);
    }

    [Theory]
    [InlineData("ck_money_out_transfer", "transfer", "target_warehouse", "")]
    [InlineData("ck_money_out_transfer", "owner_in", "target_warehouse", "")]
    [InlineData("ck_money_out_move", "transfer", "supplier", "")]
    [InlineData("ck_money_out_move", "owner_in", "supplier", "")]
    [InlineData("ck_money_out_move", "owner_in", "warehouse", "'bank'")]
    [InlineData("ck_money_out_move", "supplier", "warehouse", "'bank'")]
    public async Task The_bank_belongs_to_no_shop_and_a_move_names_no_supplier(string constraint, string kind, string named, string method) =>
        await RefusedAsync(
            PostgresErrorCodes.CheckViolation,
            constraint,
            [
                .. Move(kind).Where(change => change.Column != "number"),
                ($"{named}_id", "gen_random_uuid()"),
                ($"{named}_name", "'Name'"),
                .. method.Length == 0 ? Array.Empty<(string, string)>() : [("method", method)],
            ]);

    [Fact]
    public async Task A_payment_names_its_supplier_and_its_undo_the_same_one()
    {
        (string Column, string Value)[] nobody = [("supplier_id", "NULL"), ("supplier_name", "NULL")];
        var paid = $"'{Guid.CreateVersion7()}'";
        await RefusedAsync(PostgresErrorCodes.CheckViolation, "ck_money_out_move", [.. Move("supplier"), .. nobody]);
        await InsertAsync(_app, _tenant, [.. Move("supplier"), ("id", paid)]);

        (string, string)[] undo = [.. Move("supplier"), ("amount", "-100.00"), ("reverses_id", paid), ("reason", "'Typed twice'")];
        await RefusedAsync(
            PostgresErrorCodes.ForeignKeyViolation, "fk_money_out_reverses_supplier", [.. undo, ("supplier_id", OtherSupplier)]);
        await InsertAsync(_app, _tenant, undo);
    }

    [Theory]
    [InlineData("amount", "-99.99")]
    [InlineData("supplier_id", OtherSupplier)]
    [InlineData("entry_date", "'2026-12-22'")]
    [InlineData("currency", "'EUR'")]
    [InlineData("reverses_debt_id", "gen_random_uuid()")]
    public async Task An_undo_of_an_opening_debt_that_differs_from_it_is_refused(string column, string value)
    {
        var debt = $"'{Guid.CreateVersion7()}'";
        await OweAsync(("id", debt));
        (string, string)[] undo = [("amount", "-100.00"), ("reverses_debt_id", debt), ("reason", "'Typed wrong'")];

        await DebtRefusedAsync(PostgresErrorCodes.ForeignKeyViolation, "fk_supplier_opening_debts_reverses", [.. undo, (column, value)]);
        await OweAsync(undo);
        await DebtRefusedAsync(PostgresErrorCodes.UniqueViolation, "ux_supplier_opening_debts_one_reversal", undo);
    }

    [Theory]
    [InlineData("amount", "0")]
    [InlineData("amount", "-100.00")]
    [InlineData("reason", "'Typed wrong'")]
    public async Task An_opening_debt_is_above_zero_and_has_no_reason(string column, string value) =>
        await DebtRefusedAsync(PostgresErrorCodes.CheckViolation, "ck_supplier_opening_debts_reversal", (column, value));

    [Fact]
    public async Task An_opening_debt_is_seen_by_its_own_company_only_and_nobody_changes_it()
    {
        const string Count = "SELECT count(*) FROM payments.supplier_opening_debts";
        await OweAsync();
        await using var stranger = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), Ct);
        Assert.Equal((1, 0), (await TestDatabase.CountAsync(_app, Count, Ct), await TestDatabase.CountAsync(stranger, Count, Ct)));

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        foreach (var change in new[] { "UPDATE payments.supplier_opening_debts SET amount = 1", "DELETE FROM payments.supplier_opening_debts" })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(_app, change, Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
            await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(owner, change, Ct));
        }
    }

    [Fact]
    public async Task A_transfer_goes_to_another_till_than_it_came_from()
    {
        var shop = $"'{Guid.CreateVersion7()}'";
        (string, string)[] sameTill =
        [
            .. Move("transfer").Where(change => change.Column != "number"),
            ("target_method", "'cash'"), ("warehouse_id", shop), ("warehouse_name", "'A'"), ("target_warehouse_id", shop), ("target_warehouse_name", "'A'"),
        ];

        await RefusedAsync(PostgresErrorCodes.CheckViolation, "ck_money_out_transfer", sameTill);
        await InsertAsync(_app, _tenant, [.. sameTill, ("number", "'PK/2026/0002'"), ("target_warehouse_id", "gen_random_uuid()")]);
    }

    [Fact]
    public async Task An_expense_is_on_an_article_of_its_own_company()
    {
        await InsertAsync(_app, _tenant, ("number", "'XR/2026/0002'"), ("category", $"'{OwnCode}'"), ("category_name", "'Tea'"));
        var stranger = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, stranger, Ct);

        await RefusedAsync(
            app, stranger, PostgresErrorCodes.ForeignKeyViolation, "fk_money_out_article", ("category", $"'{OwnCode}'"), ("category_name", "'Tea'"));
    }

    [Fact]
    public async Task An_article_is_seen_by_its_own_company_only_and_the_program_deletes_none()
    {
        const string Count = "SELECT count(*) FROM payments.expense_articles";
        await using var stranger = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), Ct);
        Assert.Equal(2, await TestDatabase.CountAsync(_app, Count, Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(stranger, Count, Ct));

        var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(_app, "DELETE FROM payments.expense_articles", Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
    }

    [Theory]
    [InlineData("rent", "'Rent'", false, "ck_expense_articles_name")]
    [InlineData("0123456789abcdef", "NULL", false, "ck_expense_articles_name")]
    [InlineData("0123456789abcdef", "'  '", false, "ck_expense_articles_name")]
    [InlineData("0123456789abcdef", "E'a\\nb'", false, "ck_expense_articles_name")]
    [InlineData("salary", "NULL", true, "ck_expense_articles_for_shops")]
    public async Task An_article_outside_the_rules_is_refused(string code, string name, bool forShops, string constraint)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => AddArticleAsync(_app, _tenant, code, name, forShops));

        Assert.Equal((PostgresErrorCodes.CheckViolation, constraint), (failure.SqlState, failure.ConstraintName));
    }

    [Fact]
    public async Task The_bank_pays_for_no_single_shop() =>
        await RefusedAsync(
            PostgresErrorCodes.CheckViolation,
            "ck_money_out_expense",
            ("method", "'bank'"),
            ("warehouse_id", "gen_random_uuid()"),
            ("warehouse_name", "'Shop'"));

    [Fact]
    public async Task Two_originals_never_share_a_number() =>
        await RefusedAsync(PostgresErrorCodes.UniqueViolation, "ux_money_out_number", ("number", "'XR/2026/0001'"));

    [Fact]
    public async Task Nobody_writes_the_negated_amount()
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(_app, _tenant, ("number", "'XR/2026/0003'"), ("negated_amount", "10.00")));

        Assert.Equal("428C9", failure.SqlState);
    }

    [Theory]
    [InlineData("payments", "payment_date")]
    [InlineData("refunds", "refund_date")]
    public async Task A_payment_and_a_refund_hold_an_employee_with_the_name_or_not_at_all(string table, string date)
    {
        foreach (var (id, name) in new[] { ("gen_random_uuid()", "NULL"), ("NULL", "'Aysel'") })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(id, name));
            Assert.Equal((PostgresErrorCodes.CheckViolation, $"ck_{table}_employee"), (failure.SqlState, failure.ConstraintName));
        }

        Assert.Equal(1, await InsertAsync("NULL", "NULL"));
        Assert.Equal(1, await InsertAsync("gen_random_uuid()", "'Aysel'"));

        Task<int> InsertAsync(string id, string name) => TestDatabase.ExecuteAsync(
            _app,
            $"""
             INSERT INTO payments.{table} (id, tenant_id, invoice_id, {date}, method, amount, currency, created_at, created_by, employee_id, employee_name)
             VALUES (gen_random_uuid(), '{_tenant.Value}', gen_random_uuid(), '2026-12-23', 'bank', 10.00, 'PLN', now(), gen_random_uuid(), {id}, {name})
             """,
            Ct);
    }

    private const string OwnCode = "fedcba9876543210";

    /// <summary>The article of the default row, and one the company added.</summary>
    private static async Task AddArticlesAsync(NpgsqlConnection connection, TenantId tenant)
    {
        await AddArticleAsync(connection, tenant, "other", "NULL");
        await AddArticleAsync(connection, tenant, OwnCode, "'Tea'");
    }

    private static Task<int> AddArticleAsync(NpgsqlConnection connection, TenantId tenant, string code, string name, bool forShops = false) =>
        TestDatabase.ExecuteAsync(
            connection,
            $"""
             INSERT INTO payments.expense_articles (id, tenant_id, code, name, active, for_shops, created_at)
             VALUES (gen_random_uuid(), '{tenant.Value}', '{code}', {name}, true, {forShops}, now())
             """,
            Ct);

    private const string Supplier = "'0199f000-0000-7000-8000-00000000000a'";

    private const string OtherSupplier = "'0199f000-0000-7000-8000-00000000000b'";

    /// <summary>What a row that is no expense changes in the default row: a transfer goes from the till to the bank.</summary>
    private static (string Column, string Value)[] Move(string kind) => kind == "expense"
        ? []
        :
        [
            ("kind", $"'{kind}'"), ("category", "NULL"), ("number", "'PK/2026/0001'"),
            .. kind switch
            {
                "transfer" => [("target_method", "'bank'")],
                "supplier" => [("supplier_id", Supplier), ("supplier_name", "'Alfa MMC'")],
                _ => Array.Empty<(string, string)>(),
            },
        ];

    /// <summary>What an undo of the first expense changes in the default row.</summary>
    private (string Column, string Value)[] Undo() =>
        [("number", "'XR/2026/0001'"), ("amount", "-100.00"), ("reverses_id", $"'{_expense}'"), ("reason", "'Typed twice'")];

    /// <summary>Inserts a row the rules allow, with the given columns changed; the last value named for a column counts.</summary>
    private static Task<int> InsertAsync(NpgsqlConnection connection, TenantId tenant, params (string Column, string Value)[] changes)
    {
        var row = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["id"] = "gen_random_uuid()",
            ["tenant_id"] = $"'{tenant.Value}'",
            ["kind"] = "'expense'",
            ["category"] = "'other'",
            ["number"] = "'XR/2026/0001'",
            ["date"] = "'2026-12-23'",
            ["method"] = "'cash'",
            ["amount"] = "100.00",
            ["currency"] = "'PLN'",
            ["employee_id"] = "gen_random_uuid()",
            ["employee_name"] = "'Aysel'",
            ["created_at"] = "now()",
            ["created_by"] = "gen_random_uuid()",
        };
        foreach (var (column, value) in changes)
        {
            row[column] = value;
        }

        return TestDatabase.ExecuteAsync(
            connection, $"INSERT INTO payments.money_out ({string.Join(", ", row.Keys)}) VALUES ({string.Join(", ", row.Values)})", Ct);
    }

    private async Task DebtRefusedAsync(string state, string constraint, params (string Column, string Value)[] changes)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => OweAsync(changes));
        Assert.Equal((state, constraint), (failure.SqlState, failure.ConstraintName));
    }

    /// <summary>Inserts an opening debt the rules allow, with the given columns changed; the last value named for a column counts.</summary>
    private Task<int> OweAsync(params (string Column, string Value)[] changes)
    {
        var row = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["id"] = "gen_random_uuid()",
            ["tenant_id"] = $"'{_tenant.Value}'",
            ["supplier_id"] = Supplier,
            ["amount"] = "100.00",
            ["currency"] = "'PLN'",
            ["entry_date"] = "'2026-12-23'",
            ["created_at"] = "now()",
            ["created_by"] = "gen_random_uuid()",
        };
        foreach (var (column, value) in changes)
        {
            row[column] = value;
        }

        return TestDatabase.ExecuteAsync(
            _app, $"INSERT INTO payments.supplier_opening_debts ({string.Join(", ", row.Keys)}) VALUES ({string.Join(", ", row.Values)})", Ct);
    }

    private Task RefusedAsync(string state, string constraint, params (string Column, string Value)[] changes) =>
        RefusedAsync(_app, _tenant, state, constraint, changes);

    private static async Task RefusedAsync(
        NpgsqlConnection connection, TenantId tenant, string state, string constraint, params (string Column, string Value)[] changes)
    {
        // A number of its own unless the case names one, so that only the rule under test can refuse the row.
        var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(connection, tenant, [("number", "'XR/2026/0009'"), .. changes]));
        Assert.Equal((state, constraint), (failure.SqlState, failure.ConstraintName));
    }
}
