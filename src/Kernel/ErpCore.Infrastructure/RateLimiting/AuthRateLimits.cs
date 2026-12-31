using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace ErpCore.Infrastructure.RateLimiting;

/// <summary>
/// The limits that slow down guessing against sign-in and the token server, all fixed windows with no queue:
/// <c>RateLimiting:Strict</c> per client address (10 per 60 s) for the account pages,
/// <c>RateLimiting:SignIn</c> per client address (30 per 60 s) for the pages a sign-in passes and the sign-in callback, higher because
/// a shop's cashiers share one address and change shifts together,
/// <c>RateLimiting:Confirm</c> per client address (10 per 60 s) for the confirmation link, in a bucket of its own,
/// <c>RateLimiting:StrictEmail</c> per email address (5 per 300 s) so one account cannot be attacked from many addresses, and
/// <c>RateLimiting:Refresh</c> per user (60 per 60 s) for refresh grants. Failed sign-ins are counted twice:
/// <c>RateLimiting:SignInFailures</c> per account and client address (5 per 900 s), after which that client is refused for the
/// account until the window ends, and <c>RateLimiting:AccountFailures</c> per account from every address (20 per 900 s), whose last
/// failure locks the account. One client alone can therefore never lock an account. The address is only as good as the forwarded-headers
/// setup (docs/self-hosting.md): behind a proxy that is not trusted, every client shares the proxy's address.
/// </summary>
public sealed class AuthRateLimits : IDisposable
{
    public AuthRateLimits(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        Strict = Read(configuration, "Strict", permitLimit: 10, windowSeconds: 60);
        SignIn = Read(configuration, "SignIn", permitLimit: 30, windowSeconds: 60);
        Confirm = Read(configuration, "Confirm", permitLimit: 10, windowSeconds: 60);
        StrictEmail = Read(configuration, "StrictEmail", permitLimit: 5, windowSeconds: 300);
        Refresh = Read(configuration, "Refresh", permitLimit: 60, windowSeconds: 60);
        SignInFailures = Read(configuration, "SignInFailures", permitLimit: 5, windowSeconds: 900);
        AccountFailures = Read(configuration, "AccountFailures", permitLimit: 20, windowSeconds: 900);
        StrictIpLimiter = Partitioned(Strict);
        StrictEmailLimiter = Partitioned(StrictEmail);
        RefreshLimiter = Partitioned(Refresh);
        SignInFailureLimiter = Partitioned(SignInFailures);
        AccountFailureLimiter = Partitioned(AccountFailures);
    }

    public FixedWindowRateLimiterOptions Strict { get; }

    public FixedWindowRateLimiterOptions SignIn { get; }

    public FixedWindowRateLimiterOptions Confirm { get; }

    public FixedWindowRateLimiterOptions StrictEmail { get; }

    public FixedWindowRateLimiterOptions Refresh { get; }

    public FixedWindowRateLimiterOptions SignInFailures { get; }

    public FixedWindowRateLimiterOptions AccountFailures { get; }

    /// <summary>Keyed by client address.</summary>
    public PartitionedRateLimiter<string> StrictIpLimiter { get; }

    /// <summary>Keyed by the normalised email address.</summary>
    public PartitionedRateLimiter<string> StrictEmailLimiter { get; }

    /// <summary>Keyed by the user ID (<c>sub</c>).</summary>
    public PartitionedRateLimiter<string> RefreshLimiter { get; }

    /// <summary>Failed sign-ins, keyed by the account (its user id, or the normalised address when none matches) and the client address.</summary>
    public PartitionedRateLimiter<string> SignInFailureLimiter { get; }

    /// <summary>Failed sign-ins, keyed by the account alone (its user id, or the normalised address when none matches).</summary>
    public PartitionedRateLimiter<string> AccountFailureLimiter { get; }

    private readonly ConcurrentDictionary<string, long> _clearedFailures = new(StringComparer.Ordinal);

    /// <summary>
    /// The key <see cref="SignInFailureLimiter"/> and <see cref="AccountFailureLimiter"/> count an account's failures under: its id
    /// and how often <see cref="ClearFailures"/> ran for it, so clearing starts new windows and the old ones run out unused.
    /// </summary>
    public string FailureKey(string account) => _clearedFailures.TryGetValue(account, out var cleared) ? $"{account}#{cleared}" : account;

    /// <summary>Starts the failure counts of <paramref name="account"/> afresh, for every client address.</summary>
    public void ClearFailures(string account) => _clearedFailures.AddOrUpdate(account, 1, (_, cleared) => cleared + 1);

    /// <summary>
    /// The address as the account lookup reads it (Unicode-normalised, then upper-cased, as Identity's lookup normaliser does), so
    /// every spelling that finds the same account shares one key.
    /// </summary>
    public static string EmailKey(string? email) => (email ?? string.Empty).Trim().Normalize().ToUpperInvariant();

    /// <summary>
    /// The sign-in's own key in the limiter the other account pages share. The line break keeps it apart: no address they accept
    /// holds a control character, so a form there cannot use up somebody's sign-in.
    /// </summary>
    public static string SignInKey(string? email, string clientIp) => $"signin\n{EmailKey(email)}|{clientIp}";

    /// <summary>Whether <paramref name="key"/> still has a permit, without taking one.</summary>
    public static bool HasPermit(PartitionedRateLimiter<string> limiter, string key)
    {
        ArgumentNullException.ThrowIfNull(limiter);
        return limiter.GetStatistics(key) is not { CurrentAvailablePermits: <= 0 };
    }

    private readonly Lock _attemptGate = new();
    private readonly Dictionary<string, int> _inFlight = new(StringComparer.Ordinal);

    /// <summary>
    /// Reserves one sign-in attempt for the account and the client before the password is checked, so failed attempts and
    /// attempts in progress together stay within <see cref="SignInFailures"/> per client and <see cref="AccountFailures"/> per
    /// account, also when requests arrive at once. <c>null</c> when either allowance is used up. Disposing the reservation without
    /// <see cref="SignInAttempt.Fail"/> gives it back, so a successful or refused sign-in counts nothing.
    /// </summary>
    public SignInAttempt? TryReserveSignIn(string clientKey, string accountKey)
    {
        ArgumentNullException.ThrowIfNull(clientKey);
        ArgumentNullException.ThrowIfNull(accountKey);
        var client = "c:" + clientKey;
        var account = "a:" + accountKey;
        lock (_attemptGate)
        {
            if (Remaining(SignInFailureLimiter, SignInFailures, clientKey, client) <= 0
                || Remaining(AccountFailureLimiter, AccountFailures, accountKey, account) <= 0)
            {
                return null;
            }

            Adjust(client, 1);
            Adjust(account, 1);
        }

        return new SignInAttempt(this, clientKey, accountKey);
    }

    /// <summary>A reserved sign-in attempt; see <see cref="TryReserveSignIn"/>.</summary>
    public sealed class SignInAttempt : IDisposable
    {
        private readonly AuthRateLimits _limits;
        private readonly string _clientKey;
        private readonly string _accountKey;
        private bool _done;

        internal SignInAttempt(AuthRateLimits limits, string clientKey, string accountKey)
        {
            _limits = limits;
            _clientKey = clientKey;
            _accountKey = accountKey;
        }

        /// <summary>Counts the attempt as a failure; <c>true</c> when it used up the account's allowance, so the account is locked now.</summary>
        public bool Fail()
        {
            lock (_limits._attemptGate)
            {
                if (_done)
                {
                    return false;
                }

                _done = true;
                _limits.Adjust("c:" + _clientKey, -1);
                _limits.Adjust("a:" + _accountKey, -1);
                TryAcquire(_limits.SignInFailureLimiter, _clientKey);
                return !TryAcquire(_limits.AccountFailureLimiter, _accountKey) || !HasPermit(_limits.AccountFailureLimiter, _accountKey);
            }
        }

        public void Dispose()
        {
            lock (_limits._attemptGate)
            {
                if (_done)
                {
                    return;
                }

                _done = true;
                _limits.Adjust("c:" + _clientKey, -1);
                _limits.Adjust("a:" + _accountKey, -1);
            }
        }
    }

    private int Remaining(PartitionedRateLimiter<string> limiter, FixedWindowRateLimiterOptions options, string key, string inFlightKey) =>
        (int)(limiter.GetStatistics(key)?.CurrentAvailablePermits ?? options.PermitLimit) - _inFlight.GetValueOrDefault(inFlightKey);

    private void Adjust(string key, int by)
    {
        var count = _inFlight.GetValueOrDefault(key) + by;
        if (count <= 0)
        {
            _inFlight.Remove(key);
        }
        else
        {
            _inFlight[key] = count;
        }
    }

    public static string ClientIp(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    /// <summary>Takes one permit for <paramref name="key"/>; <c>false</c> when its window is used up.</summary>
    public static bool TryAcquire(PartitionedRateLimiter<string> limiter, string key)
    {
        ArgumentNullException.ThrowIfNull(limiter);
        using var lease = limiter.AttemptAcquire(key);
        return lease.IsAcquired;
    }

    public void Dispose()
    {
        StrictIpLimiter.Dispose();
        StrictEmailLimiter.Dispose();
        RefreshLimiter.Dispose();
        SignInFailureLimiter.Dispose();
        AccountFailureLimiter.Dispose();
    }

    private static PartitionedRateLimiter<string> Partitioned(FixedWindowRateLimiterOptions options) =>
        PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetFixedWindowLimiter(key, _ => options));

    private static FixedWindowRateLimiterOptions Read(IConfiguration configuration, string name, int permitLimit, int windowSeconds)
    {
        var section = configuration.GetSection($"RateLimiting:{name}");
        return new FixedWindowRateLimiterOptions
        {
            PermitLimit = section.GetValue("PermitLimit", permitLimit),
            Window = TimeSpan.FromSeconds(section.GetValue("WindowSeconds", windowSeconds)),
            QueueLimit = 0,
        };
    }
}
