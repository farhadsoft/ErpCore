using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>
/// Runs every module's expired-key sweep once an hour, each in its own scope so the sweeper gets that module's context. The first run
/// is a minute after start, so a host that restarts often still trims its tables.
/// </summary>
internal sealed partial class IdempotencySweepService(
    IServiceScopeFactory scopes,
    ILogger<IdempotencySweepService> logger) : BackgroundService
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
            await SweepAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task SweepAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        foreach (var sweeper in scope.ServiceProvider.GetServices<IExpiredIdempotencySweeper>())
        {
            try
            {
                var result = await sweeper.SweepAsync(cancellationToken);
                if (result.Deleted > 0)
                {
                    Swept(logger, result.Deleted, sweeper.GetType().Name);
                }

                if (result.Stuck > 0)
                {
                    // A key without its answer is a command whose outcome nobody recorded: deleting it would let the retry run it
                    // again, so it stays until a person clears it. This line is the only queue that says one exists.
                    Stuck(logger, result.Stuck, sweeper.GetType().Name);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One module's table failing does not stop the others; the next run retries it.
                SweepFailed(logger, exception, sweeper.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Count} expired idempotency key(s) from {Sweeper}.")]
    private static partial void Swept(ILogger logger, int count, string sweeper);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} idempotency key(s) of {Sweeper} have no stored answer and are never re-run; clear them once the command is confirmed.")]
    private static partial void Stuck(ILogger logger, int count, string sweeper);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The idempotency sweep failed for {Sweeper}.")]
    private static partial void SweepFailed(ILogger logger, Exception exception, string sweeper);
}
