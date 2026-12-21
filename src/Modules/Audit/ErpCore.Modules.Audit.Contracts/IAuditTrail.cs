using ErpCore.SharedKernel;

namespace ErpCore.Modules.Audit.Contracts;

/// <summary>
/// Writes a trail row for an action that has no change of its own: an export of company data is a read the trail has to answer for.
/// The row is the same <c>audit.entries</c> record the interceptors write, with the acting user and the company of the request.
/// </summary>
public interface IAuditTrail
{
    /// <param name="entityType">What was acted on, for example <c>reporting.export</c>.</param>
    /// <param name="action">What happened, for example <c>export</c>.</param>
    /// <param name="details">A JSON object with ids and counts only: never a name, an address or an amount.</param>
    Task RecordAsync(string entityType, string action, string details, CancellationToken cancellationToken);

    /// <summary>
    /// Writes a trail row for a security event with an explicit actor and company: a sign-in or a token exchange belongs to the
    /// company it names, not to the request's (the token endpoint has none). A <c>null</c> company writes a global row, for an event
    /// no company can be attributed to.
    /// </summary>
    /// <param name="entityType">What was acted on, for example <c>identity.session</c>.</param>
    /// <param name="action">What happened, for example <c>login</c>.</param>
    /// <param name="details">The changes as the JSON array <c>[{field,old,new}]</c>: ids, counts and reason codes only, plus the network fields; never a name, an address or a secret.</param>
    /// <param name="actorUserId">Who acted, when known.</param>
    /// <param name="tenant">The company the event belongs to; <c>null</c> for a global row.</param>
    Task RecordAsync(string entityType, string action, string details, Guid? actorUserId, TenantId? tenant, CancellationToken cancellationToken);
}
