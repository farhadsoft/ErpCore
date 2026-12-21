using System.Data.Common;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.IntegrationTests.Sales;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Idempotency;

/// <summary>
/// The key's session lock never stays behind on a pooled connection: not when the client goes away right after the server
/// granted it, and not when the unlock itself fails while the connection is still open. A connection returned to the pool keeps a
/// session lock until its next user's lazy reset, and any request of the key answers in progress until then.
/// </summary>
public sealed class IdempotencyLockReleaseTests(PostgresFixture postgres, FaultingLockIdempotencyHost host)
    : IAsyncLifetime, IClassFixture<FaultingLockIdempotencyHost>, IClassFixture<PostgresFixture>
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

    [Fact]
    public async Task A_client_gone_right_after_the_grant_leaves_no_lock()
    {
        var route = IdempotentRoutes.Named("payments");
        var call = await route.Prepare(_world);
        var key = Guid.NewGuid().ToString();
        var before = await call.Effect();
        host.Lock.AbortAfterGrant(key);

        await Assert.ThrowsAnyAsync<Exception>(() => IdempotentRoutes.SendAsync(_company, call, key));

        await AssertNoKeyLockAsync(route, key);
        Assert.Equal(before, await call.Effect());
        var retry = await IdempotentRoutes.SendAsync(_company, call, key);
        Assert.Equal(route.Success, retry.StatusCode);
        Assert.False(retry.Headers.TryGetValues("Idempotent-Replay", out _));
        Assert.Equal(before + 1, await call.Effect());
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("threw")]
    public async Task An_unlock_that_fails_on_an_open_connection_leaves_no_lock(string failure)
    {
        var route = IdempotentRoutes.Named("payments");
        var call = await route.Prepare(_world);
        var key = Guid.NewGuid().ToString();
        var before = await call.Effect();
        host.Lock.FailRelease(
            key,
            failure == "refused"
                ? new PostgresException(
                    "current transaction is aborted, commands ignored until end of transaction block",
                    "ERROR",
                    "ERROR",
                    PostgresErrorCodes.InFailedSqlTransaction)
                : new InvalidOperationException("fault injection: the unlock threw"));

        var answer = await IdempotentRoutes.SendAsync(_company, call, key);

        // The command committed with its answer before the hold was released: a failed unlock changes neither.
        Assert.Equal(route.Success, answer.StatusCode);
        Assert.Equal(before + 1, await call.Effect());

        // Counting locks alone is not enough: the next user of a pooled connection (the payment's own outbox handler) resets its
        // session and drops the lock with it. The session that failed to unlock must end, or it goes back to the pool locked.
        var holder = host.Lock.FailedOn ?? throw new InvalidOperationException("The unlock fault never fired.");
        await AssertNoKeyLockAsync(route, key);
        await Eventually.UntilAsync(
            _ => _world.CountAsync($"SELECT count(*) FROM pg_stat_activity WHERE pid = {holder}"),
            alive => alive == 0,
            "the session that failed to unlock closed",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(5)));
        var replay = await IdempotentRoutes.SendAsync(_company, call, key);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(before + 1, await call.Effect());
    }

    /// <summary>
    /// Once the request has closed every connection it opened, any key lock left sits on a pooled connection. A discarded connection
    /// takes its lock along as soon as its backend exits, so the count is polled; a lock on a pooled one never goes away by itself.
    /// </summary>
    private async Task AssertNoKeyLockAsync(IdempotentRoute route, string key)
    {
        await Eventually.UntilAsync(
            _ => Task.FromResult(host.Probe.OpenConnections(key)),
            open => open == 0,
            "the request's connections closed",
            Ct);
        await Eventually.UntilAsync(
            _ => _world.KeyLocksAsync(route.Module),
            locks => locks == 0,
            "no key lock left on the server",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(5)));
    }
}

/// <summary>The idempotency host with a lock that, for one armed key, loses the client right after the grant or fails the unlock.</summary>
public sealed class FaultingLockIdempotencyHost : IdempotencyHost
{
    internal FaultingLock Lock => Harness.Factory.Services.GetRequiredService<FaultingLock>();

    protected override void Configure(IServiceCollection services)
    {
        base.Configure(services);
        services.AddSingleton<FaultingLock>();
        services.AddSingleton<IIdempotencyLock>(provider => provider.GetRequiredService<FaultingLock>());
    }
}

/// <summary>The real lock, with one fault armed for one <c>Idempotency-Key</c>; the fault fires once.</summary>
internal sealed class FaultingLock(IHttpContextAccessor http) : IIdempotencyLock
{
    private readonly IdempotencyLock _inner = new();

    private Fault? _fault;

    /// <summary>The next grant under <paramref name="key"/> aborts its request before the driver hands the grant back.</summary>
    public void AbortAfterGrant(string key) => _fault = new Fault(key, ReleaseFailure: null);

    /// <summary>The next unlock under <paramref name="key"/> throws <paramref name="failure"/> instead of unlocking.</summary>
    public void FailRelease(string key, Exception failure) => _fault = new Fault(key, failure);

    /// <summary>The backend of the session whose unlock the fault failed.</summary>
    public int? FailedOn { get; private set; }

    public async Task<bool> TryAcquireAsync(DbConnection connection, string module, string resource, CancellationToken cancellationToken)
    {
        var granted = await _inner.TryAcquireAsync(connection, module, resource, cancellationToken);
        if (granted && Take(release: false) is not null)
        {
            // The server has granted the lock and the client goes away before the answer is read: a driver watching the token it was
            // given throws now, with the lock held by its session.
            http.HttpContext!.Abort();
            cancellationToken.ThrowIfCancellationRequested();
        }

        return granted;
    }

    public Task<bool> ReleaseAsync(DbConnection connection, string module, string resource)
    {
        if (Take(release: true) is { ReleaseFailure: { } failure })
        {
            FailedOn = ((NpgsqlConnection) connection).ProcessID;
            return Task.FromException<bool>(failure);
        }

        return _inner.ReleaseAsync(connection, module, resource);
    }

    private Fault? Take(bool release)
    {
        var fault = _fault;
        return fault is not null
            && (fault.ReleaseFailure is not null) == release
            && http.HttpContext?.Request.Headers[IdempotencyErrors.Header].ToString() == fault.Key
            && Interlocked.CompareExchange(ref _fault, null, fault) == fault
                ? fault
                : null;
    }

    private sealed record Fault(string Key, Exception? ReleaseFailure);
}
