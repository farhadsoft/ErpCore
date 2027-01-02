using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddOpeningAdvanceGiveBacks</c> both ways on a database that already has money of orders, and what the table refuses whoever writes
/// to it. It runs as the role that owns the tables and bypasses row-level security, as in production.
/// </summary>
public sealed class OpeningAdvanceGiveBackMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261231170314_AddOpeningAdvanceUses";

    private const string GiveBacks = "20261231231901_AddOpeningAdvanceGiveBacks";

    private const string Rows = "SELECT count(*) FROM payments.order_advances";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_back_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_back_owner_{Guid.NewGuid():N}"[..32];

    private readonly string _tenant = $"'{Guid.NewGuid()}'";

    private readonly string _advance = $"'{Guid.NewGuid()}'";

    private readonly string _customer = $"'{Guid.NewGuid()}'";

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
    public async Task Money_of_orders_goes_up_and_down_unchanged()
    {
        await MigrateAsync(Before);
        var taken = $"'{Guid.NewGuid()}'";
        (string, string)[] order = [("order_id", $"'{Guid.NewGuid()}'"), ("order_warehouse_id", $"'{Guid.NewGuid()}'"), ("kind", "'received'"), ("reason", "NULL")];
        await ExecuteAsync(Row([.. order, ("id", taken)]));
        await ExecuteAsync(Row([.. order, ("amount", "-5.00"), ("reverses_id", taken), ("reason", "'Typed wrong'")]));

        await MigrateAsync(GiveBacks);
        Assert.Equal(2, await CountAsync($"{Rows} WHERE order_id IS NOT NULL AND order_warehouse_id IS NOT NULL AND opening_advance_id IS NULL"));

        await MigrateAsync(Before);
        Assert.Equal(2, await CountAsync(Rows));
        foreach (var column in new[] { "order_id", "order_warehouse_id" })
        {
            var without = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Row([.. order, (column, "NULL")])));
            Assert.Equal((PostgresErrorCodes.NotNullViolation, column), (without.SqlState, without.ColumnName));
        }
    }

    [Fact]
    public async Task Down_stops_while_an_old_advance_is_given_back()
    {
        await AdvanceAsync();
        await ExecuteAsync(Row(Old()));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddOpeningAdvanceGiveBacks cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(Rows));
    }

    /// <summary>Every row here differs from the accepted give-back in one thing.</summary>
    [Theory]
    [InlineData("fk_order_advances_opening_advance", "opening_advance_id", "gen_random_uuid()")]
    [InlineData("fk_order_advances_opening_advance", "customer_id", "gen_random_uuid()")]
    [InlineData("fk_order_advances_opening_advance", "currency", "'USD'")]
    [InlineData("fk_order_advances_opening_advance", "tenant_id", "gen_random_uuid()")]
    [InlineData("ck_order_advances_source", "order_id", "gen_random_uuid()")]
    [InlineData("ck_order_advances_shop", "order_warehouse_id", "gen_random_uuid()")]
    [InlineData("ck_order_advances_reversal", "amount", "-5.00")]
    public async Task A_give_back_is_of_an_advance_of_the_same_company_customer_and_currency(string constraint, string column, string value)
    {
        await AdvanceAsync();

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Row([.. Old(), (column, value)])));

        Assert.Equal(constraint, refused.ConstraintName);
    }

    [Fact]
    public async Task An_old_advance_is_only_given_back_and_a_row_names_an_order_or_an_old_advance()
    {
        await AdvanceAsync();

        var taken = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Row([.. Old(), ("kind", "'received'"), ("reason", "NULL")])));
        Assert.Equal("ck_order_advances_opening_kind", taken.ConstraintName);
        var neither = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Row(("order_warehouse_id", "gen_random_uuid()"))));
        Assert.Equal("ck_order_advances_source", neither.ConstraintName);
        var noShop = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Row(("order_id", "gen_random_uuid()"))));
        Assert.Equal("ck_order_advances_shop", noShop.ConstraintName);
    }

    /// <summary>Every row here differs from the accepted undo in one thing.</summary>
    [Theory]
    [InlineData("amount", "-4.99")]
    [InlineData("method", "'cash'")]
    [InlineData("reverses_id", "gen_random_uuid()")]
    [InlineData("opening_advance_id", null)]
    public async Task An_undo_is_the_opposite_of_its_own_give_back(string column, string? value)
    {
        await AdvanceAsync();
        var other = $"'{Guid.NewGuid()}'";
        await ExecuteAsync(Advance(other));
        var givenBack = $"'{Guid.NewGuid()}'";
        await ExecuteAsync(Row([.. Old(), ("id", givenBack)]));
        (string, string)[] undo = [.. Old(), ("amount", "-5.00"), ("reverses_id", givenBack), ("reason", "'Typed wrong'")];

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Row([.. undo, (column, value ?? other)])));
        Assert.Equal("fk_order_advances_opening_reverses", refused.ConstraintName);

        await ExecuteAsync(Row(undo));
        var twice = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Row(undo)));
        Assert.Equal("ux_order_advances_one_reversal", twice.ConstraintName);
    }

    [Fact]
    public async Task The_undo_of_a_give_back_does_not_pass_as_one_of_an_order()
    {
        await AdvanceAsync();
        var givenBack = $"'{Guid.NewGuid()}'";
        await ExecuteAsync(Row([.. Old(), ("id", givenBack)]));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Row(
            ("order_id", "gen_random_uuid()"), ("order_warehouse_id", "gen_random_uuid()"), ("amount", "-5.00"), ("reverses_id", givenBack))));

        Assert.Equal("fk_order_advances_reverses", refused.ConstraintName);
    }

    private async Task AdvanceAsync()
    {
        await MigrateAsync(GiveBacks);
        await ExecuteAsync(Advance(_advance));
    }

    /// <summary>What makes a row a give-back of <see cref="_advance"/>.</summary>
    private (string Column, string Value)[] Old() => [("opening_advance_id", _advance)];

    private string Advance(string id) => $"""
        INSERT INTO payments.customer_opening_advances
          (id, tenant_id, customer_id, old_number, document_date, amount, currency, entry_date, created_at, created_by)
        VALUES ({id}, {_tenant}, {_customer}, 'AV-17', '2026-11-01', 40.10, 'AZN', '2026-12-01', now(), gen_random_uuid())
        """;

    /// <summary>5.00 given back by bank that names no source yet, with the columns given; a column given twice takes the later value.</summary>
    private string Row(params (string Column, string Value)[] changed)
    {
        var row = new Dictionary<string, string>
        {
            ["id"] = "gen_random_uuid()",
            ["tenant_id"] = _tenant,
            ["customer_id"] = _customer,
            ["kind"] = "'refund'",
            ["method"] = "'bank'",
            ["date"] = "'2026-12-20'",
            ["amount"] = "5.00",
            ["currency"] = "'AZN'",
            ["reason"] = "'Customer left'",
            ["employee_id"] = "gen_random_uuid()",
            ["employee_name"] = "'Aysel'",
            ["created_at"] = "now()",
            ["created_by"] = "gen_random_uuid()",
        };
        foreach (var (column, value) in changed)
        {
            row[column] = value;
        }

        return $"INSERT INTO payments.order_advances ({string.Join(", ", row.Keys)}) VALUES ({string.Join(", ", row.Values)})";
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
