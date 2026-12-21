using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Deletes expired host sessions once an hour, the first run a minute after start (the same rhythm as the idempotency sweep). A
/// session someone comes back to is refused and deleted by the store itself; this is for the ones nobody comes back to.
/// </summary>
internal sealed partial class HostSessionSweepService(
    HostSessionStore store,
    ILogger<HostSessionSweepService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                var deleted = await store.DeleteExpiredAsync(stoppingToken);
                if (deleted > 0)
                {
                    Swept(logger, deleted);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The next run retries; an expired session is refused on read either way.
                SweepFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Count} expired host session(s).")]
    private static partial void Swept(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The host session sweep failed.")]
    private static partial void SweepFailed(ILogger logger, Exception exception);
}
