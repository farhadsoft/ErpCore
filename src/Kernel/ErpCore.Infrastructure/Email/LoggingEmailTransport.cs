using Microsoft.Extensions.Logging;

namespace ErpCore.Infrastructure.Email;

/// <summary>
/// Development transport: writes the message to the log instead of sending it. The body holds a one-time token, which is what makes this
/// the only exception to "never log tokens" — the host refuses to start outside Development without <c>Email:Smtp:Host</c>, so this
/// transport never runs in production. An attachment is logged by name and size, never by content.
/// </summary>
public sealed partial class LoggingEmailTransport(ILogger<LoggingEmailTransport> logger) : IEmailTransport
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        LogMessage(logger, message.To, message.Subject, message.Text);
        foreach (var attachment in message.Attachments ?? [])
        {
            LogAttachment(logger, attachment.FileName, attachment.ContentType, attachment.Content.Length);
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Email to {To}: {Subject}\n{Text}")]
    private static partial void LogMessage(ILogger logger, string to, string subject, string text);

    [LoggerMessage(Level = LogLevel.Information, Message = "Email attachment {FileName} ({ContentType}, {Length} bytes)")]
    private static partial void LogAttachment(ILogger logger, string fileName, string contentType, int length);
}
