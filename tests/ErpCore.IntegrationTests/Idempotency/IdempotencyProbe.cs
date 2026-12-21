using System.Collections.Concurrent;
using System.Data.Common;
using ErpCore.Infrastructure.Idempotency;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Idempotency;

/// <summary>
/// The test seams of the idempotency tests, one interceptor on every context of the host. Each seam is armed for one
/// <c>Idempotency-Key</c> and one module context, so the handlers and the setup calls of the test never trip it:
/// a crash right after the command commits (the backend is terminated, as a dying process leaves it); a gate that holds the
/// requests of a key at the start of their transaction until all of them have arrived; a look, from inside the command's
/// transaction, at whether its own session holds the key's lock. It also counts the connections a keyed request holds at once.
/// </summary>
internal sealed class IdempotencyProbe(IHttpContextAccessor http) : IDbTransactionInterceptor, IDbConnectionInterceptor
{
    private readonly ConcurrentDictionary<string, bool> _lockSeen = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<DbConnection, Counter> _open = new();

    private readonly ConcurrentDictionary<string, Counter> _requests = new(StringComparer.Ordinal);

    private Armed? _crash;

    private Gate? _gate;

    private Armed? _lookAtLock;

    /// <summary>Hooks the probe into every context the host registered; call from the host's service configuration.</summary>
    public static void AddTo(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IdempotencyProbe>();
        var contexts = services
            .Select(descriptor => descriptor.ServiceType)
            .Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(DbContextOptions<>))
            .Select(type => type.GetGenericArguments()[0])
            .Distinct()
            .ToList();
        var hook = typeof(IdempotencyProbe).GetMethod(nameof(Hook), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        foreach (var context in contexts)
        {
            hook.MakeGenericMethod(context).Invoke(null, [services]);
        }
    }

    /// <summary>The next commit of <paramref name="context"/> that saves a command under <paramref name="key"/> kills its backend.</summary>
    public void CrashAfterCommit(string key, Type context) => _crash = new Armed(key, context);

    /// <summary>The next <paramref name="parties"/> transactions of <paramref name="context"/> under <paramref name="key"/> start together.</summary>
    public void GateTransactions(string key, Type context, int parties) => _gate = new Gate(new Armed(key, context), parties);

    /// <summary>The first transaction of <paramref name="context"/> under <paramref name="key"/> looks for the key's lock on its session.</summary>
    public void LookAtLock(string key, Type context, string module) => _lookAtLock = new Armed(key, context, module);

    /// <summary>Whether the command's own session held the key's lock when its transaction began; null when it never began one.</summary>
    public bool? LockSeen(string key) => _lockSeen.TryGetValue(key, out var seen) ? seen : null;

    /// <summary>The most connections the request of <paramref name="key"/> held open at one time, across every context.</summary>
    public int MostConnections(string key) => _requests.TryGetValue(key, out var counter) ? counter.Most : 0;

    /// <summary>The connections the request of <paramref name="key"/> still holds open; null when it never opened one.</summary>
    public int? OpenConnections(string key) => _requests.TryGetValue(key, out var counter) ? counter.Current : null;

    public async ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        if (_gate is { } gate && Matches(gate.Target, eventData.Context))
        {
            await gate.ArriveAsync();
        }

        if (_lookAtLock is { } look && Matches(look, eventData.Context) && !_lockSeen.ContainsKey(look.Key))
        {
            await using var command = connection.CreateCommand();
            command.Transaction = result;
            command.CommandText = """
                SELECT EXISTS (
                  SELECT 1 FROM pg_locks
                  WHERE locktype = 'advisory' AND objsubid = 2 AND granted
                    AND pid = pg_backend_pid() AND classid = hashtext(@class)::oid)
                """;
            var lockClass = command.CreateParameter();
            lockClass.ParameterName = "class";
            lockClass.Value = IdempotencyLock.ClassText(look.Module!);
            command.Parameters.Add(lockClass);
            _lockSeen[look.Key] = (bool) (await command.ExecuteScalarAsync(cancellationToken))!;
        }

        return result;
    }

    public async Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        // Only the commit that saved the command itself: a claim row on its own is not the command.
        if (_crash is not { } crash
            || !Matches(crash, eventData.Context)
            || !eventData.Context!.ChangeTracker.Entries().Any(entry => entry.Entity is not IdempotencyEntry)
            || Interlocked.CompareExchange(ref _crash, null, crash) != crash)
        {
            return;
        }

        await using var command = eventData.Context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT pg_terminate_backend(pg_backend_pid())";
        await command.ExecuteNonQueryAsync(CancellationToken.None);
        throw new InvalidOperationException("fault injection: the backend outlived pg_terminate_backend");
    }

    public void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Opened(connection);

    public Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Opened(connection);
        return Task.CompletedTask;
    }

    public void ConnectionClosed(DbConnection connection, ConnectionEndEventData eventData) => Closed(connection);

    public Task ConnectionClosedAsync(DbConnection connection, ConnectionEndEventData eventData)
    {
        Closed(connection);
        return Task.CompletedTask;
    }

    private void Opened(DbConnection connection)
    {
        if (KeyOf() is { Length: > 0 } key)
        {
            var counter = _requests.GetOrAdd(key, _ => new Counter());
            _open[connection] = counter;
            counter.Open();
        }
    }

    private void Closed(DbConnection connection)
    {
        if (_open.TryRemove(connection, out var counter))
        {
            counter.Close();
        }
    }

    private string? KeyOf() => http.HttpContext?.Request.Headers[IdempotencyErrors.Header].ToString();

    private bool Matches(Armed armed, DbContext? context) => context?.GetType() == armed.Context && KeyOf() == armed.Key;

    private static void Hook<TContext>(IServiceCollection services)
        where TContext : DbContext =>
        services.ConfigureDbContext<TContext>((provider, options) => options.AddInterceptors(provider.GetRequiredService<IdempotencyProbe>()));

    private sealed record Armed(string Key, Type Context, string? Module = null);

    private sealed class Counter
    {
        private readonly Lock _gate = new();

        private int _open;

        private int _most;

        public int Most
        {
            get
            {
                lock (_gate)
                {
                    return _most;
                }
            }
        }

        public int Current
        {
            get
            {
                lock (_gate)
                {
                    return _open;
                }
            }
        }

        public void Open()
        {
            lock (_gate)
            {
                _most = Math.Max(_most, ++_open);
            }
        }

        public void Close()
        {
            lock (_gate)
            {
                _open--;
            }
        }
    }

    private sealed class Gate(Armed target, int parties)
    {
        private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _arrived;

        public Armed Target => target;

        public async Task ArriveAsync()
        {
            if (Interlocked.Increment(ref _arrived) == parties)
            {
                _all.SetResult();
            }

            await _all.Task.WaitAsync(TestTimeouts.Default);
        }
    }
}
