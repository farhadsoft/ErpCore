using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddCustomerOpeningDebts</c> both ways, and what its table refuses whoever writes to it. It runs as the role that owns the tables and
/// bypasses row-level security, as in production.
/// </summary>
public sealed class CustomerOpeningDebtMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261225154953_AddMoneyOpenings";

    private const string OldDebts = "20261226064807_AddCustomerOpeningDebts";

    private const string Tables =
        "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'payments' AND table_name = 'customer_opening_debts'";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_debt_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_debt_owner_{Guid.NewGuid():N}"[..32];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"CREATE ROLE {_role} WITH LOGIN PASSWORD '{RolePassword}' NOSUPERUSER BYPASSRLS NOCREATEDB NOCREATEROLE", Ct);
        await TestDatabase.ExecuteAsync(owner, $"GRANT erpcore_idempotency_sweeper TO {_role} WITH SET TRUE, INHERIT FALSE", Ct);
        await TestDatabase.ExecuteAsync(owner, $"CREATE DATABASE {_database} OWNER {_role}", Ct);
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearPool(new NpgsqlConnection(ConnectionString()));
        NpgsqlConnection.ClearPool(new NpgsqlConnection(ConnectionString(asRole: true)));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, CancellationToken.None);
        await TestDatabase.ExecuteAsync(owner, $"DROP DATABASE IF EXISTS {_database} WITH (FORCE)", CancellationToken.None);
        await TestDatabase.ExecuteAsync(owner, $"DROP ROLE IF EXISTS {_role}", CancellationToken.None);
    }

    [Fact]
    public async Task The_table_comes_with_the_upgrade_and_goes_with_its_down_while_no_debt_is_recorded()
    {
        await MigrateAsync(Before);
        Assert.Equal(0, await CountAsync(Tables));

        await MigrateAsync(OldDebts);
        Assert.Equal(1, await CountAsync(Tables));

        await MigrateAsync(Before);
        Assert.Equal(0, await CountAsync(Tables));
    }

    [Fact]
    public async Task Down_stops_while_a_debt_is_recorded()
    {
        await MigrateAsync(OldDebts);
        await ExecuteAsync(Row("gen_random_uuid()", "gen_random_uuid()"));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddCustomerOpeningDebts cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM payments.customer_opening_debts"));
    }

    /// <summary>Every row here differs from the accepted reversal in one thing.</summary>
    [Theory]
    [InlineData("fk_customer_opening_debts_reverses", "amount", "-40.00")]
    [InlineData("fk_customer_opening_debts_reverses", "entry_date", "'2026-12-02'")]
    [InlineData("fk_customer_opening_debts_reverses", "currency", "'USD'")]
    [InlineData("fk_customer_opening_debts_reverses", "customer_id", "gen_random_uuid()")]
    [InlineData("ck_customer_opening_debts_reversal", "amount", "40.10")]
    [InlineData("ck_customer_opening_debts_reversal", "reason", "NULL")]
    [InlineData("ck_customer_opening_debts_reversal", "reason", "E'a\\nb'")]
    public async Task A_reversal_is_the_opposite_of_its_own_debt_on_its_date(string constraint, string column, string value)
    {
        await MigrateAsync(OldDebts);
        var (tenant, debt, customer) = ($"'{Guid.NewGuid()}'", $"'{Guid.NewGuid()}'", $"'{Guid.NewGuid()}'");
        await ExecuteAsync(Row(debt, tenant, ("customer_id", customer)));
        (string, string)[] reversal = [("customer_id", customer), ("amount", "-40.10"), ("reverses_debt_id", debt), ("reason", "'Typed wrong'")];

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(Row("gen_random_uuid()", tenant, [.. reversal, (column, value)])));
        Assert.Equal(constraint, refused.ConstraintName);

        await ExecuteAsync(Row("gen_random_uuid()", tenant, reversal));
        var twice = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Row("gen_random_uuid()", tenant, reversal)));
        Assert.Equal("ux_customer_opening_debts_one_reversal", twice.ConstraintName);
    }

    [Theory]
    [InlineData("ck_customer_opening_debts_reversal", "amount", "0.00")]
    [InlineData("ck_customer_opening_debts_reversal", "amount", "-1.00")]
    [InlineData("ck_customer_opening_debts_reversal", "reason", "'Why'")]
    [InlineData("ck_customer_opening_debts_number", "old_number", "''")]
    [InlineData("ck_customer_opening_debts_number", "old_number", "' N'")]
    [InlineData("ck_customer_opening_debts_number", "old_number", "E'a\\tb'")]
    [InlineData("ck_customer_opening_debts_dates", "document_date", "'2026-12-01'")]
    [InlineData("ck_customer_opening_debts_dates", "due_date", "'2026-10-31'")]
    public async Task A_debt_outside_the_rules_is_refused(string constraint, string column, string value)
    {
        await MigrateAsync(OldDebts);

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(Row("gen_random_uuid()", "gen_random_uuid()", (column, value))));

        Assert.Equal(constraint, refused.ConstraintName);
    }

    /// <summary>A debt of 40.10, or what differs from it in the columns given; a column given twice takes the later value.</summary>
    private static string Row(string id, string tenant, params (string Column, string Value)[] changed)
    {
        var row = new Dictionary<string, string>
        {
            ["id"] = id,
            ["tenant_id"] = tenant,
            ["customer_id"] = "gen_random_uuid()",
            ["old_number"] = "'INV-17'",
            ["document_date"] = "'2026-11-01'",
            ["amount"] = "40.10",
            ["currency"] = "'AZN'",
            ["entry_date"] = "'2026-12-01'",
            ["created_at"] = "now()",
            ["created_by"] = "gen_random_uuid()",
        };
        foreach (var (column, value) in changed)
        {
            row[column] = value;
        }

        return $"INSERT INTO payments.customer_opening_debts ({string.Join(", ", row.Keys)}) VALUES ({string.Join(", ", row.Values)})";
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(ConnectionString(), Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(ConnectionString(), Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    private async Task MigrateAsync(string target)
    {
        var options = new DbContextOptionsBuilder<PaymentsDbContext>();
        options.UseErpPostgres(ConnectionString(asRole: true), typeof(PaymentsDbContext));
        await using var context = new PaymentsDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    private string ConnectionString(bool asRole = false)
    {
        var builder = new NpgsqlConnectionStringBuilder(postgres.MigrationsConnectionString) { Database = _database };
        if (asRole)
        {
            builder.Username = _role;
            builder.Password = RolePassword;
        }

        return builder.ConnectionString;
    }
}
