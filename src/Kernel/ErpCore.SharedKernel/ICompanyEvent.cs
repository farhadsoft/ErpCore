namespace ErpCore.SharedKernel;

/// <summary>
/// A published business event that belongs to one company and, when a person caused it, names that person.
///
/// It exists so the message pipeline can put a handler in the right company before any database work starts: the middleware reads
/// <see cref="TenantId"/> and <see cref="ActorUserId"/> from the message itself, because an event handled on a background listener
/// arrives with no HTTP request and therefore no ambient company.
/// </summary>
public interface ICompanyEvent
{
    TenantId TenantId { get; }

    /// <summary>The user whose action produced the event; null only when no person caused it.</summary>
    Guid? ActorUserId { get; }
}
