using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>payments.payments</c>, <c>payments.refunds</c>, <c>payments.money_out</c>, <c>payments.order_advances</c>,
/// <c>payments.advance_applications</c>, <c>payments.money_openings</c> and the counts of the tills are financial records: the runtime role may only read
/// and append, and the trigger refuses UPDATE, DELETE and TRUNCATE for every role, the table owner included. A mistake is corrected by a later counter-entry, never by an edit.
/// </summary>
public sealed class PaymentAppendOnlyTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("payments")]
    [InlineData("refunds")]
    [InlineData("money_out")]
    [InlineData("order_advances")]
    [InlineData("advance_applications")]
    [InlineData("money_openings")]
    [InlineData("customer_opening_debts")]
    [InlineData("customer_opening_advances")]
    [InlineData("till_counts")]
    [InlineData("till_count_reasons")]
    public async Task The_runtime_role_may_append_and_read_but_not_update_or_delete(string table)
    {
        var tenant = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        await InsertAsync(app, table, tenant);

        foreach (var statement in new[]
                 {
                     $"UPDATE payments.{table} SET {Changed(table)}",
                     $"DELETE FROM payments.{table}",
                     $"TRUNCATE payments.{table}",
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
                $"SELECT count(*) FROM payments.{table} WHERE tenant_id = '{tenant.Value}'",
                Ct));
    }

    [Theory]
    [InlineData("payments")]
    [InlineData("refunds")]
    [InlineData("money_out")]
    [InlineData("order_advances")]
    [InlineData("advance_applications")]
    [InlineData("money_openings")]
    [InlineData("customer_opening_debts")]
    [InlineData("customer_opening_advances")]
    [InlineData("till_counts")]
    [InlineData("till_count_reasons")]
    public async Task PreventMutation_refuses_update_and_delete_even_for_the_owner(string table)
    {
        var tenant = TenantId.New();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await InsertAsync(owner, table, tenant);

        foreach (var (statement, operation) in new[]
                 {
                     ($"UPDATE payments.{table} SET {Changed(table)}", "UPDATE"),
                     ($"DELETE FROM payments.{table}", "DELETE"),
                     // CASCADE: a table that others point at is otherwise refused by the foreign key before the trigger speaks.
                     ($"TRUNCATE payments.{table} CASCADE", "TRUNCATE"),
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(owner, statement, Ct));

            Assert.Equal(PostgresErrorCodes.RestrictViolation, failure.SqlState);
            Assert.Contains(
                $"payments.{table} is append-only: {operation} is not allowed",
                failure.MessageText,
                StringComparison.Ordinal);
        }
    }

    private static string Changed(string table) => table switch
    {
        "till_counts" => "counted = 5",
        "till_count_reasons" => "reason = 'Another one'",
        _ => "amount = 5",
    };

    private static async Task InsertAsync(NpgsqlConnection connection, string table, TenantId tenant)
    {
        if (table is "till_counts" or "till_count_reasons")
        {
            var count = Guid.CreateVersion7();
            await TestDatabase.ExecuteAsync(
                connection,
                $"""
                 INSERT INTO payments.till_counts (id, tenant_id, date, counted, expected, currency, created_at, created_by)
                 VALUES ('{count}', '{tenant.Value}', '2026-11-28', 10.00, 12.00, 'PLN', now(), gen_random_uuid());
                 """,
                Ct);
            if (table == "till_count_reasons")
            {
                await TestDatabase.ExecuteAsync(
                    connection,
                    $"""
                     INSERT INTO payments.till_count_reasons (id, tenant_id, count_id, reason, created_at, created_by)
                     VALUES (gen_random_uuid(), '{tenant.Value}', '{count}', 'Change', now(), gen_random_uuid());
                     """,
                    Ct);
            }

            return;
        }

        if (table == "money_out")
        {
            // An expense points at an article of its own company.
            await TestDatabase.ExecuteAsync(
                connection,
                $"""
                 INSERT INTO payments.expense_articles (id, tenant_id, code, active, for_shops, created_at)
                 VALUES (gen_random_uuid(), '{tenant.Value}', 'other', true, false, now());
                 """,
                Ct);
        }

        // The columns every table has, then what only this one needs.
        var (columns, values) = table switch
        {
            "payments" => ("method, invoice_id, payment_date", "'bank', gen_random_uuid(), '2026-11-28'"),
            "refunds" => ("method, invoice_id, refund_date", "'bank', gen_random_uuid(), '2026-11-28'"),
            "order_advances" => (
                "method, kind, order_id, customer_id, order_warehouse_id, date, employee_id, employee_name",
                "'bank', 'received', gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), '2026-11-28', gen_random_uuid(), 'Aysel'"),
            "advance_applications" => ("order_id, invoice_id, date", "gen_random_uuid(), gen_random_uuid(), '2026-11-28'"),
            "money_openings" => ("method, date", "'bank', '2026-11-28'"),
            "customer_opening_debts" or "customer_opening_advances" => (
                "customer_id, old_number, document_date, entry_date", "gen_random_uuid(), 'INV-1', '2026-10-01', '2026-11-28'"),
            _ => (
                "method, kind, category, number, date, employee_id, employee_name",
                "'bank', 'expense', 'other', 'XR/2026/0001', '2026-11-28', gen_random_uuid(), 'Aysel'"),
        };
        await TestDatabase.ExecuteAsync(
            connection,
            $"""
             INSERT INTO payments.{table} (id, tenant_id, amount, currency, created_at, created_by, {columns})
             VALUES ('{Guid.CreateVersion7()}', '{tenant.Value}', 10.00, 'PLN', now(), '{Guid.CreateVersion7()}', {values});
             """,
            Ct);
    }
}
