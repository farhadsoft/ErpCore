using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// What <c>payments.order_advances</c> and <c>payments.advance_applications</c> refuse by themselves, whatever the service does: a row is
/// taken back once, by a row of the same company and order for exactly the opposite amount, and an invoice uses an order's money once.
/// Written as the runtime role.
/// </summary>
public sealed class OrderAdvanceDatabaseTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Advances = "order_advances";

    private const string Applications = "advance_applications";

    private readonly TenantId _tenant = TenantId.New();

    private readonly Guid _original = Guid.CreateVersion7();

    private readonly Guid _order = Guid.CreateVersion7();

    private readonly Guid _invoice = Guid.CreateVersion7();

    private NpgsqlConnection _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        await InsertAsync(_app, Advances, _tenant, ("id", $"'{_original}'"));
        await InsertAsync(_app, Applications, _tenant, ("id", $"'{_original}'"));
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    [Theory]
    [InlineData(Advances)]
    [InlineData(Applications)]
    public async Task A_row_is_undone_once_and_a_second_undo_is_refused(string table)
    {
        await InsertAsync(_app, table, _tenant, Undo());

        await RefusedAsync(table, PostgresErrorCodes.UniqueViolation, $"ux_{table}_one_reversal", Undo());
    }

    [Theory]
    [InlineData(Advances, "order_id", "gen_random_uuid()")]
    [InlineData(Advances, "kind", "'refund'")]
    [InlineData(Advances, "currency", "'EUR'")]
    [InlineData(Advances, "method", "'bank'")]
    [InlineData(Advances, "amount", "-99.99")]
    [InlineData(Advances, "reverses_id", "gen_random_uuid()")]
    [InlineData(Applications, "order_id", "gen_random_uuid()")]
    [InlineData(Applications, "invoice_id", "gen_random_uuid()")]
    [InlineData(Applications, "currency", "'EUR'")]
    [InlineData(Applications, "amount", "-99.99")]
    [InlineData(Applications, "reverses_id", "gen_random_uuid()")]
    public async Task An_undo_that_differs_from_its_original_is_refused(string table, string column, string value) =>
        await RefusedAsync(table, PostgresErrorCodes.ForeignKeyViolation, $"fk_{table}_reverses", [.. Undo(), (column, value)]);

    [Theory]
    [InlineData(Advances)]
    [InlineData(Applications)]
    public async Task An_undo_of_another_companys_row_is_refused(string table)
    {
        var stranger = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, stranger, Ct);

        await RefusedAsync(app, stranger, table, PostgresErrorCodes.ForeignKeyViolation, $"fk_{table}_reverses", Undo());
    }

    [Theory]
    [InlineData(Advances, true, "amount", "100.00")]
    [InlineData(Advances, true, "reason", "NULL")]
    [InlineData(Advances, true, "reason", "'   '")]
    [InlineData(Advances, true, "reason", "E'a\\nb'")]
    [InlineData(Advances, false, "amount", "0")]
    [InlineData(Advances, false, "amount", "-100.00")]
    [InlineData(Advances, false, "reason", "'Typed twice'")]
    [InlineData(Advances, false, "kind", "'refund'")]
    [InlineData(Applications, true, "amount", "100.00")]
    [InlineData(Applications, true, "reason", "NULL")]
    [InlineData(Applications, true, "reason", "'   '")]
    [InlineData(Applications, true, "reason", "E'a\\nb'")]
    [InlineData(Applications, false, "amount", "0")]
    [InlineData(Applications, false, "amount", "-100.00")]
    [InlineData(Applications, false, "reason", "'Typed twice'")]
    public async Task A_row_is_negative_exactly_when_it_is_an_undo_and_has_a_reason_when_money_goes_back(
        string table, bool undo, string column, string value) =>
        await RefusedAsync(table, PostgresErrorCodes.CheckViolation, $"ck_{table}_reversal", [.. undo ? Undo() : [], (column, value)]);

    [Theory]
    [InlineData("kind", "'gift'")]
    [InlineData("method", "'cheque'")]
    public async Task A_value_outside_the_rules_is_refused(string column, string value) =>
        await RefusedAsync(Advances, PostgresErrorCodes.CheckViolation, $"ck_order_advances_{column}", (column, value));

    [Fact]
    public async Task An_invoice_uses_the_money_of_its_order_once() =>
        await RefusedAsync(Applications, PostgresErrorCodes.UniqueViolation, "ux_advance_applications_invoice", ("invoice_id", $"'{_invoice}'"));

    [Theory]
    [InlineData(Advances)]
    [InlineData(Applications)]
    public async Task Nobody_writes_the_negated_amount(string table)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(
            _app, table, _tenant, ("invoice_id", "gen_random_uuid()"), ("negated_amount", "10.00")));

        Assert.Equal("428C9", failure.SqlState);
    }

    /// <summary>What an undo of the first row changes in the default row.</summary>
    private (string Column, string Value)[] Undo() =>
        [("amount", "-100.00"), ("reverses_id", $"'{_original}'"), ("reason", "'Typed twice'")];

    /// <summary>Inserts a row the rules allow, with the given columns changed; the last value named for a column counts.</summary>
    private Task<int> InsertAsync(NpgsqlConnection connection, string table, TenantId tenant, params (string Column, string Value)[] changes)
    {
        var row = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["id"] = "gen_random_uuid()",
            ["tenant_id"] = $"'{tenant.Value}'",
            ["order_id"] = $"'{_order}'",
            ["date"] = "'2026-12-23'",
            ["amount"] = "100.00",
            ["currency"] = "'AZN'",
            ["created_at"] = "now()",
            ["created_by"] = "gen_random_uuid()",
        };
        if (table == Applications)
        {
            row["invoice_id"] = $"'{_invoice}'";
        }
        else
        {
            row["customer_id"] = "gen_random_uuid()";
            row["order_warehouse_id"] = "gen_random_uuid()";
            row["kind"] = "'received'";
            row["method"] = "'cash'";
            row["employee_id"] = "gen_random_uuid()";
            row["employee_name"] = "'Aysel'";
        }

        foreach (var (column, value) in changes.Where(change => table == Applications || change.Column != "invoice_id"))
        {
            row[column] = value;
        }

        return TestDatabase.ExecuteAsync(
            connection, $"INSERT INTO payments.{table} ({string.Join(", ", row.Keys)}) VALUES ({string.Join(", ", row.Values)})", Ct);
    }

    private Task RefusedAsync(string table, string state, string constraint, params (string Column, string Value)[] changes) =>
        RefusedAsync(_app, _tenant, table, state, constraint, changes);

    private async Task RefusedAsync(
        NpgsqlConnection connection, TenantId tenant, string table, string state, string constraint, params (string Column, string Value)[] changes)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(connection, table, tenant, changes));
        Assert.Equal((state, constraint), (failure.SqlState, failure.ConstraintName));
    }
}
