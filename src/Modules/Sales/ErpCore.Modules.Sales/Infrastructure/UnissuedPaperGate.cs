using System.Threading.RateLimiting;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The limits on papers that are drawn on every request and stored nowhere: the preview of a draft and the simple form
/// (ERPCO-913). In memory, per instance of the app.
/// </summary>
internal sealed class UnissuedPaperOptions
{
    public const string Section = "Sales:Print";

    /// <summary>How many of them one company may ask for in a minute.</summary>
    public int PerCompanyPerMinute { get; set; } = 60;

    /// <summary>How many may wait for their turn, how many of those places one company may hold, and for how long one waits.</summary>
    public int Waiting { get; set; } = 16;

    public int WaitingPerCompany { get; set; } = 6;

    public int WaitSeconds { get; set; } = 10;

    public bool IsValid => PerCompanyPerMinute > 0 && Waiting > 0 && WaitingPerCompany > 0 && WaitSeconds > 0;
}

/// <summary>
/// Lets one unissued paper at a time draw. Every render of the process passes one lock (<c>InvoicePdfRenderer.Gate</c>), so without
/// this line a burst of previews would stand in front of an invoice being issued; with it at most one does. Issued documents never
/// come here.
/// </summary>
internal sealed class UnissuedPaperGate(IOptions<UnissuedPaperOptions> options) : IDisposable
{
    /// <summary>The fact of a refusal that the answer's <c>Retry-After</c> header repeats.</summary>
    public const string RetryAfter = "retryAfterSeconds";

    private const int BusyRetrySeconds = 5;

    private readonly HeavyReadGate _line = new(new HeavyReadLimits(
        options.Value.Waiting,
        options.Value.WaitingPerCompany,
        options.Value.WaitSeconds));

    private readonly PartitionedRateLimiter<TenantId> _minute = PartitionedRateLimiter.Create<TenantId, TenantId>(company =>
        RateLimitPartition.GetFixedWindowLimiter(company, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = options.Value.PerCompanyPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));

    /// <summary>The turn to draw one paper, to be disposed when it is drawn; or why there is none and when to ask again.</summary>
    public async Task<Result<IDisposable>> EnterAsync(TenantId company, CancellationToken cancellationToken)
    {
        using var lease = _minute.AttemptAcquire(company);
        if (!lease.IsAcquired)
        {
            var wait = lease.TryGetMetadata(MetadataName.RetryAfter, out var left) ? left : TimeSpan.FromMinutes(1);
            return Refused(
                "sales.print_rate_limited",
                $"Your company asked for more than {options.Value.PerCompanyPerMinute} previews and simple forms in a minute. Try again in a minute.",
                Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)));
        }

        return await _line.TryEnterAsync(company, cancellationToken) is { } turn
            ? Result.Success(turn)
            : Refused("sales.print_busy", "Other previews and simple forms are being prepared. Try again in a few seconds.", BusyRetrySeconds);
    }

    public void Dispose() => _minute.Dispose();

    private static Result<IDisposable> Refused(string code, string message, int retryAfterSeconds) =>
        Result.Failure<IDisposable>(new Error(
            code,
            message,
            Extensions: new Dictionary<string, object?> { [RetryAfter] = retryAfterSeconds }));
}
