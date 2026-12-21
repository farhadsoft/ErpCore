using ErpCore.SharedKernel;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Ai.Application;

/// <summary>
/// The rate limits of Design 11, in memory per instance: one proposal in flight per user, at most
/// <see cref="AiLimits.ProposalsPerUserPerHour"/> per user in a rolling hour, <see cref="AiLimits.ProposalsPerCompanyPerDay"/>
/// per company in a rolling day and <see cref="AiLimits.ProposalsPerInstancePerDay"/> for all companies together in a rolling day.
/// Each window is a list of the times of the proposals it counts; every call prunes every list, so no
/// key outlives its window. The keys come from the signed-in user and the current company, never from a request body. A slot that is
/// granted counts whatever the proposal's outcome: a refused proposal or a failed provider call still costs the company money.
/// </summary>
internal sealed class ProposalLimiter(IOptions<AiLimits> options, TimeProvider time)
{
    public static readonly TimeSpan UserWindow = TimeSpan.FromHours(1);

    public static readonly TimeSpan CompanyWindow = TimeSpan.FromDays(1);

    /// <summary>What a caller who is refused because a proposal is still running is told to wait.</summary>
    public static readonly TimeSpan InFlightRetry = TimeSpan.FromSeconds(1);

    private readonly AiLimits _limits = options.Value;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Queue<DateTimeOffset>> _users = [];
    private readonly Dictionary<TenantId, Queue<DateTimeOffset>> _companies = [];
    private readonly Queue<DateTimeOffset> _instance = new();
    private readonly HashSet<Guid> _inFlight = [];

    /// <summary>Takes a slot for one proposal, or says why not and when to try again. Dispose the slot when the proposal ends.</summary>
    public LimitDecision TryAcquire(Guid user, TenantId company)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            Prune(_users, now, UserWindow);
            Prune(_companies, now, CompanyWindow);
            Prune(_instance, now, CompanyWindow);

            if (_inFlight.Contains(user))
            {
                return LimitDecision.Refused(LimitReason.InFlight, InFlightRetry);
            }

            var userStamps = _users.TryGetValue(user, out var u) ? u : null;
            if (userStamps is not null && userStamps.Count >= _limits.ProposalsPerUserPerHour)
            {
                return LimitDecision.Refused(LimitReason.User, RetryAfter(userStamps, now, UserWindow));
            }

            var companyStamps = _companies.TryGetValue(company, out var c) ? c : null;
            if (companyStamps is not null && companyStamps.Count >= _limits.ProposalsPerCompanyPerDay)
            {
                return LimitDecision.Refused(LimitReason.Company, RetryAfter(companyStamps, now, CompanyWindow));
            }

            if (_instance.Count >= _limits.ProposalsPerInstancePerDay)
            {
                return LimitDecision.Refused(LimitReason.Instance, RetryAfter(_instance, now, CompanyWindow));
            }

            Stamp(_users, user, now);
            Stamp(_companies, company, now);
            _instance.Enqueue(now);
            _inFlight.Add(user);
            return LimitDecision.Granted(new Slot(this, user));
        }
    }

    /// <summary>How many proposals are running now, on this instance.</summary>
    public int InFlightCount
    {
        get
        {
            lock (_gate)
            {
                return _inFlight.Count;
            }
        }
    }

    private void Release(Guid user)
    {
        lock (_gate)
        {
            _inFlight.Remove(user);
        }
    }

    private static void Prune<TKey>(Dictionary<TKey, Queue<DateTimeOffset>> windows, DateTimeOffset now, TimeSpan window)
        where TKey : notnull
    {
        List<TKey>? empty = null;
        foreach (var (key, stamps) in windows)
        {
            while (stamps.Count > 0 && stamps.Peek() + window <= now)
            {
                stamps.Dequeue();
            }

            if (stamps.Count == 0)
            {
                (empty ??= []).Add(key);
            }
        }

        foreach (var key in empty ?? [])
        {
            windows.Remove(key);
        }
    }

    private static void Prune(Queue<DateTimeOffset> stamps, DateTimeOffset now, TimeSpan window)
    {
        while (stamps.Count > 0 && stamps.Peek() + window <= now)
        {
            stamps.Dequeue();
        }
    }

    private static void Stamp<TKey>(Dictionary<TKey, Queue<DateTimeOffset>> windows, TKey key, DateTimeOffset now)
        where TKey : notnull
    {
        if (!windows.TryGetValue(key, out var stamps))
        {
            stamps = new Queue<DateTimeOffset>();
            windows[key] = stamps;
        }

        stamps.Enqueue(now);
    }

    /// <summary>When the oldest proposal in the window leaves it, in whole seconds and at least one.</summary>
    private static TimeSpan RetryAfter(Queue<DateTimeOffset> stamps, DateTimeOffset now, TimeSpan window)
    {
        var wait = stamps.Peek() + window - now;
        return TimeSpan.FromSeconds(Math.Max(1, Math.Ceiling(wait.TotalSeconds)));
    }

    /// <summary>A granted slot: disposing it ends the proposal in flight. Its stamps stay in the windows.</summary>
    internal sealed class Slot(ProposalLimiter owner, Guid user) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                owner.Release(user);
            }
        }
    }
}

/// <summary>Why a proposal was refused.</summary>
internal enum LimitReason
{
    None,
    InFlight,
    User,
    Company,
    Instance,
}

/// <summary>A slot, or the reason there is none and how long to wait.</summary>
internal sealed record LimitDecision(ProposalLimiter.Slot? Slot, LimitReason Reason, TimeSpan RetryAfter)
{
    public static LimitDecision Granted(ProposalLimiter.Slot slot) => new(slot, LimitReason.None, TimeSpan.Zero);

    public static LimitDecision Refused(LimitReason reason, TimeSpan retryAfter) => new(null, reason, retryAfter);
}
