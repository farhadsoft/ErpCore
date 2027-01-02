using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddOpeningAdvanceUses</c> both ways on a database that already has uses of an order's money, and what the table refuses whoever
/// writes to it. It runs as the role that owns the tables and bypasses row-level security, as in production.
/// </summary>
public sealed class OpeningAdvanceUseMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261231151711_AddCustomerOpeningAdvances";

    private const string Uses = "20261231170314_AddOpeningAdvanceUses";

    private const string Rows = "SELECT count(*) FROM payments.advance_applications";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_use_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_use_owner_{Guid.NewGuid():N}"[..32];

    private readonly string _tenant = $"'{Guid.NewGuid()}'";

    private readonly string _advance = $"'{Guid.NewGuid()}'";

    private readonly string _customer = $"'{Guid.NewGuid()}'";

    private readonly string _invoice = $"'{Guid.NewGuid()}'";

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
    public async Task Uses_of_an_orders_money_go_up_and_down_unchanged()
    {
        await MigrateAsync(Before);
        var used = $"'{Guid.NewGuid()}'";
        (string, string)[] order = [("order_id", $"'{Guid.NewGuid()}'"), ("invoice_id", _invoice)];
        await ExecuteAsync(Use([.. order, ("id", used)]));
        await ExecuteAsync(Use([.. order, ("amount", "-5.00"), ("reverses_id", used), ("reason", "'Typed wrong'")]));

        await MigrateAsync(Uses);
        Assert.Equal(2, await CountAsync($"{Rows} WHERE order_id IS NOT NULL AND opening_advance_id IS NULL AND customer_id IS NULL"));

        // The rule of an order's money is as it was: an invoice uses it once.
        var twice = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Use(order)));
        Assert.Equal("ux_advance_applications_invoice", twice.ConstraintName);

        await MigrateAsync(Before);
        Assert.Equal(2, await CountAsync(Rows));
        twice = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Use(order)));
        Assert.Equal("ux_advance_applications_invoice", twice.ConstraintName);
        var without = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Use()));
        Assert.Equal(PostgresErrorCodes.NotNullViolation, without.SqlState);
    }

    [Fact]
    public async Task Down_stops_while_an_invoice_uses_an_old_advance()
    {
        await AdvanceAsync();
        await ExecuteAsync(Use(Old()));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddOpeningAdvanceUses cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(Rows));
    }

    /// <summary>Every row here differs from the accepted use in one thing.</summary>
    [Theory]
    [InlineData("fk_advance_applications_opening_advance", "opening_advance_id", "gen_random_uuid()")]
    [InlineData("fk_advance_applications_opening_advance", "customer_id", "gen_random_uuid()")]
    [InlineData("fk_advance_applications_opening_advance", "currency", "'USD'")]
    [InlineData("fk_advance_applications_opening_advance", "tenant_id", "gen_random_uuid()")]
    [InlineData("ck_advance_applications_customer", "customer_id", "NULL")]
    [InlineData("ck_advance_applications_source", "order_id", "gen_random_uuid()")]
    [InlineData("ck_advance_applications_reversal", "amount", "-5.00")]
    public async Task A_use_is_of_an_advance_of_the_same_company_customer_and_currency(string constraint, string column, string value)
    {
        await AdvanceAsync();

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Use([.. Old(), (column, value)])));

        Assert.Equal(constraint, refused.ConstraintName);
    }

    [Fact]
    public async Task A_use_names_an_order_or_an_old_advance()
    {
        await MigrateAsync(Uses);

        var neither = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Use()));
        Assert.Equal("ck_advance_applications_source", neither.ConstraintName);
        var stray = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(Use(("order_id", "gen_random_uuid()"), ("customer_id", _customer))));
        Assert.Equal("ck_advance_applications_customer", stray.ConstraintName);
    }

    /// <summary>Every row here differs from the accepted undo in one thing.</summary>
    [Theory]
    [InlineData("amount", "-4.99")]
    [InlineData("invoice_id", "gen_random_uuid()")]
    [InlineData("reverses_id", "gen_random_uuid()")]
    [InlineData("opening_advance_id", null)]
    public async Task An_undo_is_the_opposite_of_its_own_use(string column, string? value)
    {
        await AdvanceAsync();
        var other = $"'{Guid.NewGuid()}'";
        await ExecuteAsync(Advance(other));
        var used = $"'{Guid.NewGuid()}'";
        await ExecuteAsync(Use([.. Old(), ("id", used)]));
        (string, string)[] undo = [.. Old(), ("amount", "-5.00"), ("reverses_id", used), ("reason", "'Typed wrong'")];

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Use([.. undo, (column, value ?? other)])));
        Assert.Equal("fk_advance_applications_opening_reverses", refused.ConstraintName);

        await ExecuteAsync(Use(undo));
        var twice = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Use(undo)));
        Assert.Equal("ux_advance_applications_one_reversal", twice.ConstraintName);
    }

    [Fact]
    public async Task The_undo_of_a_use_of_an_old_advance_does_not_pass_as_one_of_an_order()
    {
        await AdvanceAsync();
        var used = $"'{Guid.NewGuid()}'";
        await ExecuteAsync(Use([.. Old(), ("id", used)]));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Use(
            ("order_id", "gen_random_uuid()"), ("invoice_id", _invoice), ("amount", "-5.00"), ("reverses_id", used), ("reason", "'Typed wrong'"))));

        Assert.Equal("fk_advance_applications_reverses", refused.ConstraintName);
    }

    [Fact]
    public async Task One_invoice_uses_several_old_advances()
    {
        await AdvanceAsync();
        var other = $"'{Guid.NewGuid()}'";
        await ExecuteAsync(Advance(other));

        await ExecuteAsync(Use(Old()));
        await ExecuteAsync(Use([.. Old(), ("opening_advance_id", other)]));

        Assert.Equal(2, await CountAsync(Rows));
    }

    private async Task AdvanceAsync()
    {
        await MigrateAsync(Uses);
        await ExecuteAsync(Advance(_advance));
    }

    /// <summary>What makes a use one of <see cref="_advance"/>.</summary>
    private (string Column, string Value)[] Old() =>
        [("opening_advance_id", _advance), ("customer_id", _customer), ("invoice_id", _invoice)];

    private string Advance(string id) => $"""
        INSERT INTO payments.customer_opening_advances
          (id, tenant_id, customer_id, old_number, document_date, amount, currency, entry_date, created_at, created_by)
        VALUES ({id}, {_tenant}, {_customer}, 'AV-17', '2026-11-01', 40.10, 'AZN', '2026-12-01', now(), gen_random_uuid())
        """;

    /// <summary>A use of 5.00 that names no source yet, with the columns given; a column given twice takes the later value.</summary>
    private string Use(params (string Column, string Value)[] changed)
    {
        var row = new Dictionary<string, string>
        {
            ["id"] = "gen_random_uuid()",
            ["tenant_id"] = _tenant,
            ["invoice_id"] = "gen_random_uuid()",
            ["date"] = "'2026-12-20'",
            ["amount"] = "5.00",
            ["currency"] = "'AZN'",
            ["created_at"] = "now()",
            ["created_by"] = "gen_random_uuid()",
        };
        foreach (var (column, value) in changed)
        {
            row[column] = value;
        }

        return $"INSERT INTO payments.advance_applications ({string.Join(", ", row.Keys)}) VALUES ({string.Join(", ", row.Values)})";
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
