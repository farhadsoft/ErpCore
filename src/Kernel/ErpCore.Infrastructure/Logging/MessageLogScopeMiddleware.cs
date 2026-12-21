using ErpCore.SharedKernel;
using Wolverine;

namespace ErpCore.Infrastructure.Logging;

/// <summary>
/// Gives every line a message handler writes the company and the user of its event, as a request's lines get them from
/// <see cref="RequestLoggingMiddleware"/>; the trace id is the handler's activity, which Wolverine continues from the sending request.
/// Applied in <see cref="Messaging.WolverineExtensions"/> to the same handlers as the tenant middleware (an <see cref="ICompanyEvent"/>
/// message), and independent of it: the values come from the event, not from the tenant holder the other middleware fills.
/// </summary>
public sealed class MessageLogScopeMiddleware
{
    private IDisposable? _scope;

    public void Before(Envelope envelope)
    {
        if (envelope.Message is ICompanyEvent message)
        {
            _scope = ErpLogContext.Push(ErpLogScope.ForMessage(message.TenantId.Value, message.ActorUserId));
        }
    }

    public void Finally() => _scope?.Dispose();
}
