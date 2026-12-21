using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>payments.payments</c> is a financial record: the runtime role may only read and append, and the trigger refuses UPDATE, DELETE and
/// TRUNCATE for every role, the table owner included. A mistake is corrected by a later counter-entry, never by an edit.
/// </summary>
public sealed class PaymentAppendOnlyTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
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
                     "UPDATE payments.payments SET amount = 5",
                     "DELETE FROM payments.payments",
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
                $"SELECT count(*) FROM payments.payments WHERE tenant_id = '{tenant.Value}'",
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
                     ("UPDATE payments.payments SET amount = 5", "UPDATE"),
                     ("DELETE FROM payments.payments", "DELETE"),
                     ("TRUNCATE payments.payments", "TRUNCATE"),
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(owner, statement, Ct));

            Assert.Equal(PostgresErrorCodes.RestrictViolation, failure.SqlState);
            Assert.Contains(
                $"payments.payments is append-only: {operation} is not allowed",
                failure.MessageText,
                StringComparison.Ordinal);
        }
    }

    private static Task<int> InsertAsync(NpgsqlConnection connection, TenantId tenant) =>
        TestDatabase.ExecuteAsync(
            connection,
            $"""
             INSERT INTO payments.payments (id, tenant_id, invoice_id, payment_date, method, amount, currency, created_at, created_by)
             VALUES ('{Guid.CreateVersion7()}', '{tenant.Value}', '{Guid.CreateVersion7()}', '2026-11-28', 'bank', 10.00, 'PLN', now(), NULL);
             """,
            Ct);
}
