using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Audit.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Audit;

/// <summary>
/// A security event names its company, and the row-level policy of <c>audit.entries</c> must see that company for the write itself,
/// not the one the connection published when it opened. One scope writes for two companies on a connection that is already open (as it
/// is after an audit sink lent the context a caller's connection): each row lands under its own company.
/// </summary>
public sealed class AuditTrailTenantTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Two_companies_written_in_one_scope_on_an_open_connection_each_get_their_own_row()
    {
        var first = new TenantId(Guid.NewGuid());
        var second = new TenantId(Guid.NewGuid());
        var marker = $"tenant-switch-{Guid.NewGuid():N}";
        var details = AuditChanges.Serialize([new AuditFieldChange("reason", null, marker)]);

        await using (var scope = _harness.Factory.Services.CreateAsyncScope())
        {
            var tenant = scope.ServiceProvider.GetRequiredService<TenantContext>();
            var db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditTrail>();

            // The connection opens under the first company and stays open: the interceptor publishes app.tenant_id only now.
            tenant.Current = first;
            await db.Database.OpenConnectionAsync(Ct);

            await audit.RecordAsync("identity.session", "logout", details, actorUserId: null, first, Ct);
            await audit.RecordAsync("identity.session", "logout", details, actorUserId: null, second, Ct);

            // The request's own company is unchanged afterwards, in the context and on the still-open connection: the second company
            // was set for its own transaction only.
            Assert.Equal(first, tenant.Current);
            await using var setting = db.Database.GetDbConnection().CreateCommand();
            setting.CommandText = "SELECT current_setting('app.tenant_id', true)";
            Assert.Equal(first.Value.ToString(), (string?)await setting.ExecuteScalarAsync(Ct));
        }

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = owner.CreateCommand();
        command.CommandText = "SELECT tenant_id FROM audit.entries WHERE changes @> @filter::jsonb ORDER BY occurred_at, id";
        command.Parameters.AddWithValue("filter", $$"""[{"field":"reason","new":"{{marker}}"}]""");
        var tenants = new List<Guid>();
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                tenants.Add(reader.GetGuid(0));
            }
        }

        Assert.Equal([first.Value, second.Value], tenants);
    }

    [Fact]
    public async Task A_company_event_refuses_to_join_a_transaction_already_open_on_its_context()
    {
        var company = new TenantId(Guid.NewGuid());
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company;
        var db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditTrail>();

        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            audit.RecordAsync("identity.session", "logout", AuditChanges.Serialize([]), actorUserId: null, company, Ct));
        Assert.Equal("A security event is its own save; it joins no other transaction.", refused.Message);
    }
}
