using System.Diagnostics.CodeAnalysis;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.SharedKernel;
using Wolverine;

namespace ErpCore.Infrastructure.Messaging;

/// <summary>
/// Puts a message handler in the company of its message, before the handler runs and therefore before any connection opens: the
/// tenant interceptor publishes the company to PostgreSQL on connection open, so the row-level policy sees it. A background listener
/// has no HTTP request to copy the company from, and an event carries it, which is why <see cref="ICompanyEvent"/> exists.
///
/// Conventional middleware (a <c>Before</c> method); applied to every handler whose message implements <see cref="ICompanyEvent"/> in
/// <see cref="WolverineExtensions"/>. It reads the message from the envelope: Wolverine binds a middleware parameter to the message
/// only when its type is the message type, so the shared interface arrives through <see cref="Envelope.Message"/>.
/// </summary>
public sealed class MessageTenantMiddleware
{
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Wolverine's AddMiddleware<T> takes an instantiable type argument; a static class cannot be one.")]
    public void Before(Envelope envelope, TenantContext context)
    {
        if (envelope.Message is ICompanyEvent message)
        {
            context.Current = message.TenantId;
            context.UserId = message.ActorUserId;
        }
    }
}
