using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// What <c>payments.payments</c> refuses by itself about old debts: a payment pays an invoice or a debt, never both or neither, the debt
/// is one of the same company, and an undo names what its payment named. Written as the runtime role.
/// </summary>
public sealed class DebtPaymentDatabaseTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private readonly TenantId _tenant = TenantId.New();

    private readonly Guid _debt = Guid.CreateVersion7();

    private readonly Guid _otherDebt = Guid.CreateVersion7();

    private readonly Guid _payment = Guid.CreateVersion7();

    private NpgsqlConnection _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        foreach (var debt in new[] { _debt, _otherDebt })
        {
            await TestDatabase.ExecuteAsync(
                _app,
                $"""
                 INSERT INTO payments.customer_opening_debts
                   (id, tenant_id, customer_id, old_number, document_date, amount, currency, entry_date, created_at, created_by)
                 VALUES ('{debt}', '{_tenant.Value}', gen_random_uuid(), 'N', '2026-11-01', 100.00, 'AZN', '2026-12-01', now(), gen_random_uuid())
                 """,
                Ct);
        }

        await InsertAsync(_app, _tenant, _payment, invoice: null, _debt, 30.00m);
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public async Task An_undo_names_the_debt_of_its_payment()
    {
        await InsertAsync(_app, _tenant, Guid.CreateVersion7(), invoice: null, _debt, -30.00m, _payment);
    }

    [Theory]
    [InlineData("another debt")]
    [InlineData("an invoice")]
    [InlineData("an invoice with the debt's id")]
    public async Task An_undo_that_names_something_else_is_refused(string named)
    {
        var (invoice, debt) = named switch
        {
            "another debt" => ((Guid?)null, (Guid?)_otherDebt),
            "an invoice" => (Guid.CreateVersion7(), null),
            _ => (_debt, null),
        };

        await RefusedAsync(
            () => InsertAsync(_app, _tenant, Guid.CreateVersion7(), invoice, debt, -30.00m, _payment),
            PostgresErrorCodes.ForeignKeyViolation,
            "fk_payments_reverses");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_payment_names_an_invoice_or_a_debt_and_not_both(bool both) =>
        await RefusedAsync(
            () => InsertAsync(_app, _tenant, Guid.CreateVersion7(), both ? Guid.CreateVersion7() : null, both ? _debt : null, 1.00m),
            PostgresErrorCodes.CheckViolation,
            "ck_payments_target");

    [Fact]
    public async Task A_debt_that_is_not_there_is_refused() =>
        await RefusedAsync(
            () => InsertAsync(_app, _tenant, Guid.CreateVersion7(), invoice: null, Guid.CreateVersion7(), 1.00m),
            PostgresErrorCodes.ForeignKeyViolation,
            "fk_payments_opening_debt");

    [Fact]
    public async Task A_debt_of_another_company_is_refused()
    {
        var stranger = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, stranger, Ct);

        await RefusedAsync(
            () => InsertAsync(app, stranger, Guid.CreateVersion7(), invoice: null, _debt, 1.00m),
            PostgresErrorCodes.ForeignKeyViolation,
            "fk_payments_opening_debt");
    }

    private static async Task RefusedAsync(Func<Task> insert, string state, string constraint)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(insert);
        Assert.Equal((state, constraint), (failure.SqlState, failure.ConstraintName));
    }

    private static async Task InsertAsync(
        NpgsqlConnection connection, TenantId tenant, Guid id, Guid? invoice, Guid? debt, decimal amount, Guid? reverses = null)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO payments.payments
              (id, tenant_id, invoice_id, opening_debt_id, payment_date, method, amount, currency, created_at, reverses_payment_id, reason)
            VALUES (@id, @tenant, @invoice, @debt, '2026-12-23', 'bank', @amount, 'AZN', now(), @reverses, @reason)
            """,
            connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.Add(Optional("invoice", invoice));
        command.Parameters.Add(Optional("debt", debt));
        command.Parameters.AddWithValue("amount", amount);
        command.Parameters.Add(Optional("reverses", reverses));
        command.Parameters.Add(new NpgsqlParameter("reason", NpgsqlTypes.NpgsqlDbType.Varchar) { Value = reverses is null ? DBNull.Value : "Typed twice" });
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static NpgsqlParameter Optional(string name, Guid? value) =>
        new(name, NpgsqlTypes.NpgsqlDbType.Uuid) { Value = value ?? (object)DBNull.Value };
}
