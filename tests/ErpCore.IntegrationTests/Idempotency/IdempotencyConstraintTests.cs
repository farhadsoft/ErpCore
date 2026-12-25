using System.Data.Common;
using System.Net;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.IntegrationTests.Sales;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Idempotency;

/// <summary>
/// The session lock is not what keeps a key from running twice: with a lock that grants every request, two requests of one key that
/// both found it free and both began their transaction still record one command, because the key row is written in the command's
/// transaction under the unique index on <c>(tenant_id, key, endpoint)</c>. The loser rolls back and replays the winner's answer —
/// also when it refused instead of colliding, since a refusal is stored before the client sees it.
/// </summary>
public sealed class IdempotencyConstraintTests(PostgresFixture postgres, UnlockedIdempotencyHost host)
    : IAsyncLifetime, IClassFixture<UnlockedIdempotencyHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _company = null!;

    private RouteWorld _world = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _company = await host.OpenCompanyAsync(postgres);
        _world = new RouteWorld(_company);
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Theory]
    [InlineData("payments")]
    [InlineData("orders")]
    public async Task Without_the_lock_the_constraint_records_one_command(string name)
    {
        var route = IdempotentRoutes.Named(name);
        var call = await route.Prepare(_world);
        var key = Guid.NewGuid().ToString();
        var before = await call.Effect();

        await AssertOneCommandAsync(route, call, key, before);
    }

    [Fact]
    public async Task Without_the_lock_a_refusing_loser_replays_the_winner()
    {
        // The payment takes the whole balance, so the loser, once it gets the receivable lock, refuses instead of colliding.
        var route = IdempotentRoutes.Named("payments");
        var invoice = await _world.PostedInvoiceAsync();
        var call = new RouteCall(
            "/api/payments/payments",
            new { invoiceId = invoice, amount = "73.80", method = "bank", paymentDate = IdempotentRoutes.Today },
            () => _world.CountAsync($"SELECT count(*) FROM payments.payments WHERE tenant_id = '{_world.Tenant}'"));

        await AssertOneCommandAsync(route, call, Guid.NewGuid().ToString(), before: 0);
    }

    /// <summary>
    /// Two members with one key, both past the lock and the key read: one records its command, and the other, colliding with the row
    /// (a part payment) or refusing after it (a full one), is told the key is used and reads nothing of the winner's.
    /// </summary>
    [Theory]
    [InlineData("10.00")]
    [InlineData("73.80")]
    public async Task Without_the_lock_another_user_who_loses_is_told_the_key_is_used(string amount)
    {
        var route = IdempotentRoutes.Named("payments");
        var invoice = await _world.PostedInvoiceAsync();
        var call = new RouteCall(
            "/api/payments/payments",
            new { invoiceId = invoice, amount, method = "bank", paymentDate = IdempotentRoutes.Today },
            () => _world.CountAsync($"SELECT count(*) FROM payments.payments WHERE tenant_id = '{_world.Tenant}'"));
        using var other = await OtherMember.WithoutCostsAsync(_company);
        var key = Guid.NewGuid().ToString();
        host.Probe.GateTransactions(key, route.Context, parties: 2);

        var answers = await Task.WhenAll(
            IdempotentRoutes.SendAsync(_company, call, key),
            IdempotentRoutes.SendAsync(other.Client, call, key));

        Assert.Equal(1, await call.Effect());
        Assert.Single(answers, answer => answer.StatusCode == route.Success);
        var refused = Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains("idempotency.key_used", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.All(answers, answer => Assert.False(answer.Headers.Contains("Idempotent-Replay")));
        var rows = await _world.KeyRowsAsync(route.Module, key);
        Assert.Equal((1L, 0L), (rows.Answered, rows.Bodyless));
    }

    private async Task AssertOneCommandAsync(IdempotentRoute route, RouteCall call, string key, long before)
    {
        host.Probe.GateTransactions(key, route.Context, parties: 2);

        var answers = await Task.WhenAll(
            IdempotentRoutes.SendAsync(_company, call, key),
            IdempotentRoutes.SendAsync(_company, call, key));

        Assert.Equal(before + 1, await call.Effect());
        Assert.All(answers, answer => Assert.Equal(route.Success, answer.StatusCode));
        Assert.Single(answers, answer => answer.Headers.TryGetValues("Idempotent-Replay", out _));
        var bodies = await Task.WhenAll(answers.Select(answer => answer.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(bodies[0], bodies[1]);
        var rows = await _world.KeyRowsAsync(route.Module, key);
        Assert.Equal((1L, 0L), (rows.Answered, rows.Bodyless));
    }
}

/// <summary>The idempotency host with a lock that grants every request, so only the unique index stands between two executions.</summary>
public sealed class UnlockedIdempotencyHost : IdempotencyHost
{
    protected override void Configure(IServiceCollection services)
    {
        base.Configure(services);
        services.AddSingleton<IIdempotencyLock, GrantingLock>();
    }

    private sealed class GrantingLock : IIdempotencyLock
    {
        public Task<bool> TryAcquireAsync(DbConnection connection, string module, string resource, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<bool> ReleaseAsync(DbConnection connection, string module, string resource) => Task.FromResult(true);
    }
}
