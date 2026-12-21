using System.Collections.Concurrent;
using ErpCore.Infrastructure.Email;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>Takes the place of the mail transport and keeps every message, so a test can read the link a user would have been sent.</summary>
internal sealed class CapturingEmailTransport : IEmailTransport
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public IReadOnlyList<EmailMessage> Messages => [.. _messages];

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }
}
