using ErpCore.Infrastructure.Email;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Sends the mail of the anonymous account pages behind their answers. Kept in memory only: a message lost to a restart is asked for
/// again on the same page. A stopping host waits for what is on its way.
/// </summary>
internal sealed partial class AccountMail(IEmailTransport transport, ILogger<AccountMail> logger) : IAccountMailQueue, IAccountMail, IHostedService
{
    /// <summary>A mail server that hangs must not pile up messages without end.</summary>
    private const int MaxWaiting = 500;

    private static readonly TimeSpan SendTimeout = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private int _waiting;
    private TaskCompletionSource? _idle;

    public void Post(EmailMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        lock (_gate)
        {
            if (_waiting >= MaxWaiting)
            {
                LogDropped(logger, message.Subject);
                return;
            }

            _waiting++;
        }

        _ = Task.Run(() => SendAsync(message));
    }

    public Task WhenSentAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _waiting == 0
                ? Task.CompletedTask
                : (_idle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task.WaitAsync(cancellationToken);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await WhenSentAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            LogNotSentAtStop(logger);
        }
    }

    private async Task SendAsync(EmailMessage message)
    {
        try
        {
            using var timeout = new CancellationTokenSource(SendTimeout);
            await transport.SendAsync(message, timeout.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The page has answered already, so the log is the only place left to say it.
            LogFailed(logger, exception, message.Subject);
        }
        finally
        {
            lock (_gate)
            {
                if (--_waiting == 0)
                {
                    _idle?.SetResult();
                    _idle = null;
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The message \"{Subject}\" was not sent: check the mail server.")]
    private static partial void LogFailed(ILogger logger, Exception exception, string subject);

    [LoggerMessage(Level = LogLevel.Error, Message = "The message \"{Subject}\" was dropped: too many messages wait for the mail server.")]
    private static partial void LogDropped(ILogger logger, string subject);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The host stopped before every account message was sent.")]
    private static partial void LogNotSentAtStop(ILogger logger);
}
