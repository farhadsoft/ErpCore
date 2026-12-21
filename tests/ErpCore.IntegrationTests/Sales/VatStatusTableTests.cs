using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Sales.Application;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// <c>sales.vat_statuses</c> (PR 1): the company's VAT-status history. It is append-only for every role, the table owner
/// included, one company never sees another's rows, and the reader answers with the status in force on a date.
/// </summary>
public sealed class VatStatusTableTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_vat_status_history_is_append_only()
    {
        var tenant = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        await InsertAsync(app, tenant, "2026-01-01", isVatPayer: false, "2026-12-01 10:00:00+00");

        foreach (var statement in new[]
                 {
                     "UPDATE sales.vat_statuses SET is_vat_payer = true",
                     "DELETE FROM sales.vat_statuses",
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, statement, Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
        }

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        foreach (var (statement, operation) in new[]
                 {
                     ("UPDATE sales.vat_statuses SET is_vat_payer = true", "UPDATE"),
                     ("DELETE FROM sales.vat_statuses", "DELETE"),
                     ("TRUNCATE sales.vat_statuses", "TRUNCATE"),
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(owner, statement, Ct));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, failure.SqlState);
            Assert.Contains(
                $"sales.vat_statuses is append-only: {operation} is not allowed",
                failure.MessageText,
                StringComparison.Ordinal);
        }

        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                app,
                $"SELECT count(*) FROM sales.vat_statuses WHERE tenant_id = '{tenant.Value}' AND NOT is_vat_payer",
                Ct));
    }

    [Fact]
    public async Task Another_company_sees_no_vat_statuses()
    {
        var first = TenantId.New();
        var second = TenantId.New();
        await using (var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, first, Ct))
        {
            await InsertAsync(app, first, "2026-01-01", isVatPayer: false, "2026-12-01 10:00:00+00");
            Assert.Equal(1, await TestDatabase.CountAsync(app, "SELECT count(*) FROM sales.vat_statuses", Ct));
        }

        await using var other = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, second, Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(other, "SELECT count(*) FROM sales.vat_statuses", Ct));
    }

    [Fact]
    public async Task The_reader_returns_the_status_in_force_on_a_date()
    {
        var tenant = TenantId.New();
        var neighbour = TenantId.New();
        await using (var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct))
        {
            await InsertAsync(app, tenant, "2026-03-01", isVatPayer: false, "2026-12-01 10:00:00+00");
            await InsertAsync(app, tenant, "2026-06-01", isVatPayer: true, "2026-12-01 10:00:00+00");
        }

        await using (var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, neighbour, Ct))
        {
            await InsertAsync(app, neighbour, "2026-01-01", isVatPayer: false, "2026-12-01 10:00:00+00");
        }

        await using var harness = new BffHarness(postgres);
        await harness.InitializeAsync();
        await using var scope = harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        var reader = scope.ServiceProvider.GetRequiredService<IVatStatusReader>();

        Assert.True(await reader.IsPayerOnAsync(new DateOnly(2026, 2, 28), Ct));
        Assert.False(await reader.IsPayerOnAsync(new DateOnly(2026, 3, 1), Ct));
        Assert.False(await reader.IsPayerOnAsync(new DateOnly(2026, 5, 31), Ct));
        Assert.True(await reader.IsPayerOnAsync(new DateOnly(2026, 6, 1), Ct));
    }

    private static Task<int> InsertAsync(
        NpgsqlConnection connection,
        TenantId tenant,
        string effectiveFrom,
        bool isVatPayer,
        string recordedAt) =>
        TestDatabase.ExecuteAsync(
            connection,
            $"""
             INSERT INTO sales.vat_statuses (id, tenant_id, effective_from, is_vat_payer, recorded_at, recorded_by)
             VALUES ('{Guid.CreateVersion7()}', '{tenant.Value}', '{effectiveFrom}', {(isVatPayer ? "true" : "false")}, '{recordedAt}', NULL);
             """,
            Ct);
}
