using System.Collections.Concurrent;
using ErpCore.Infrastructure.Email;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>Takes the place of the mail transport and keeps every message, so a test can read the link a user would have been sent.</summary>
internal sealed class CapturingEmailTransport : IEmailTransport
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    /// <summary>Waits for the mail that leaves behind a page's answer; the owner of the host sets it.</summary>
    public Action? BeforeRead { get; set; }

    /// <summary>A mail server that does not answer until this completes.</summary>
    public Task Hold { get; set; } = Task.CompletedTask;

    /// <summary>A mail server that is down.</summary>
    public bool Fails { get; set; }

    public IReadOnlyList<EmailMessage> Messages
    {
        get
        {
            BeforeRead?.Invoke();
            return [.. _messages];
        }
    }

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        await Hold;
        if (Fails)
        {
            throw new InvalidOperationException("The mail server is down.");
        }

        _messages.Enqueue(message);
    }
}
