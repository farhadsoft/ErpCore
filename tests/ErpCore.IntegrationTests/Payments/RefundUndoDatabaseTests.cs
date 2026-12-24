using System.Globalization;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// What <c>payments.refunds</c> refuses by itself, whatever the service does: a refund is taken back once, by a row of the same
/// company, invoice, currency and method for exactly the opposite amount, with a reason on one line. Written as the runtime role.
/// </summary>
public sealed class RefundUndoDatabaseTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private readonly TenantId _tenant = TenantId.New();

    private readonly Row _refund = new(Guid.CreateVersion7(), Guid.CreateVersion7(), 100.00m, "PLN", "bank", null, null);

    private NpgsqlConnection _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Row Undo => _refund with { Id = Guid.CreateVersion7(), Amount = -100.00m, Reverses = _refund.Id, Reason = "Typed twice" };

    public async ValueTask InitializeAsync()
    {
        _app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        await InsertAsync(_app, _tenant, _refund);
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public async Task A_second_undo_of_one_refund_is_refused()
    {
        await InsertAsync(_app, _tenant, Undo);

        await RefusedAsync(Undo, PostgresErrorCodes.UniqueViolation, "ux_refunds_one_reversal");
    }

    [Theory]
    [InlineData("invoice")]
    [InlineData("currency")]
    [InlineData("method")]
    [InlineData("amount")]
    [InlineData("refund")]
    public async Task An_undo_that_differs_from_its_refund_is_refused(string difference)
    {
        var row = difference switch
        {
            "invoice" => Undo with { Invoice = Guid.CreateVersion7() },
            "currency" => Undo with { Currency = "EUR" },
            "method" => Undo with { Method = "cash" },
            "amount" => Undo with { Amount = -99.99m },
            _ => Undo with { Reverses = Guid.CreateVersion7() },
        };

        await RefusedAsync(row, PostgresErrorCodes.ForeignKeyViolation, "fk_refunds_reverses");
    }

    [Fact]
    public async Task An_undo_of_another_companys_refund_is_refused()
    {
        var stranger = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, stranger, Ct);

        await RefusedAsync(app, stranger, Undo, PostgresErrorCodes.ForeignKeyViolation, "fk_refunds_reverses");
    }

    [Theory]
    [InlineData("a positive undo")]
    [InlineData("a zero undo")]
    [InlineData("a zero refund")]
    [InlineData("a negative refund")]
    [InlineData("a refund with a reason")]
    [InlineData("an undo without a reason")]
    [InlineData("an undo with a blank reason")]
    public async Task A_row_is_negative_exactly_when_it_is_an_undo_with_a_reason(string shape)
    {
        var refund = _refund with { Id = Guid.CreateVersion7() };
        var row = shape switch
        {
            "a positive undo" => Undo with { Amount = 100.00m },
            "a zero undo" => Undo with { Amount = 0m },
            "a zero refund" => refund with { Amount = 0m },
            "a negative refund" => refund with { Amount = -100.00m },
            "a refund with a reason" => refund with { Reason = "Typed twice" },
            "an undo without a reason" => Undo with { Reason = null },
            _ => Undo with { Reason = "   " },
        };

        await RefusedAsync(row, PostgresErrorCodes.CheckViolation, "ck_refunds_reversal");
    }

    [Theory]
    [InlineData("\u0001")]
    [InlineData("\t")]
    [InlineData("\n")]
    [InlineData("\u001f")]
    [InlineData("\u007f")]
    [InlineData("\u0085")]
    [InlineData("\u009f")]
    public async Task A_reason_with_a_control_character_is_refused(string control) =>
        await RefusedAsync(Undo with { Reason = $"a{control}b" }, PostgresErrorCodes.CheckViolation, "ck_refunds_reversal");

    [Fact]
    public async Task A_reason_in_any_script_is_taken()
    {
        var undo = Undo with { Reason = "Səhv məbləğ, \u00a0Помилка «ґ» — ż" };
        await InsertAsync(_app, _tenant, undo);

        Assert.Equal(
            1,
            await TestDatabase.CountAsync(_app, $"SELECT count(*) FROM payments.refunds WHERE id = '{undo.Id}' AND negated_amount = 100.00", Ct));
    }

    [Fact]
    public async Task Nobody_writes_the_negated_amount()
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            _app,
            $"""
             INSERT INTO payments.refunds (id, tenant_id, invoice_id, refund_date, method, amount, currency, created_at, created_by, negated_amount)
             VALUES ('{Guid.CreateVersion7()}', '{_tenant.Value}', '{Guid.CreateVersion7()}', '2026-12-23', 'bank', 10.00, 'PLN', now(), gen_random_uuid(), 10.00)
             """,
            Ct));

        Assert.Equal("428C9", failure.SqlState);
    }

    private Task RefusedAsync(Row row, string state, string constraint) => RefusedAsync(_app, _tenant, row, state, constraint);

    private static async Task RefusedAsync(NpgsqlConnection connection, TenantId tenant, Row row, string state, string constraint)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(connection, tenant, row));
        Assert.Equal((state, constraint), (failure.SqlState, failure.ConstraintName));
    }

    private static async Task InsertAsync(NpgsqlConnection connection, TenantId tenant, Row row)
    {
        await using var command = new NpgsqlCommand(
            $"""
             INSERT INTO payments.refunds (id, tenant_id, invoice_id, refund_date, method, amount, currency, created_at, created_by, reverses_refund_id, reason)
             VALUES (@id, @tenant, @invoice, '2026-12-23', @method, {row.Amount.ToString(CultureInfo.InvariantCulture)}, @currency, now(), gen_random_uuid(), @reverses, @reason)
             """,
            connection);
        command.Parameters.AddWithValue("id", row.Id);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("invoice", row.Invoice);
        command.Parameters.AddWithValue("method", row.Method);
        command.Parameters.AddWithValue("currency", row.Currency);
        command.Parameters.Add(new NpgsqlParameter("reverses", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = row.Reverses ?? (object)DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("reason", NpgsqlTypes.NpgsqlDbType.Varchar) { Value = row.Reason ?? (object)DBNull.Value });
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private sealed record Row(Guid Id, Guid Invoice, decimal Amount, string Currency, string Method, Guid? Reverses, string? Reason);
}
