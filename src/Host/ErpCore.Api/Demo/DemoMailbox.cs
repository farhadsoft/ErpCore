using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Email;

namespace ErpCore.Api.Demo;

/// <summary>
/// The Development transport plus a copy of every message it logged. The demo seed reads the confirmation and invitation links out of
/// it, instead of asking another API where its own token went.
/// </summary>
internal sealed partial class DemoMailbox(ILogger<LoggingEmailTransport> logger) : IEmailTransport
{
    private readonly LoggingEmailTransport _log = new(logger);

    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        _sent.Enqueue(message);
        return _log.SendAsync(message, cancellationToken);
    }

    /// <summary>The first link in the latest message to <paramref name="to"/>, which is the one-time token the seed still needs.</summary>
    public Uri LastLink(string to)
    {
        var text = _sent.Where(message => string.Equals(message.To, to, StringComparison.OrdinalIgnoreCase))
            .LastOrDefault()?.Text;

        if (text is null)
        {
            throw new InvalidOperationException($"Demo seed: no email to {to} was sent.");
        }

        var link = LinkPattern().Match(text);
        return link.Success
            ? new Uri(link.Value)
            : throw new InvalidOperationException($"Demo seed: the email to {to} carries no link.");
    }

    // The plain-text part puts the link after a label, so it ends at the first whitespace. Development serves plain http.
    [GeneratedRegex("https?://[^\\s\"]+")]
    private static partial Regex LinkPattern();
}
