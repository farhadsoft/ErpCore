using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>
/// One remembered command: the client's <c>Idempotency-Key</c> for one endpoint of one company, with the response it produced. The row
/// is per module schema (architecture rule 2 forbids one cross-schema table), so every module that accepts a key maps its own table.
/// The row lives 24 hours from its creation. It is written once, already holding its answer, inside the command's own transaction (or,
/// for a refusal, right after it); a row without a body is a claim an earlier version left, and is never re-executed.
/// </summary>
public sealed class IdempotencyEntry : ITenantOwned
{
    /// <summary>How long a key is remembered, measured from its creation: time only, never the session.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private IdempotencyEntry()
    {
        Key = string.Empty;
        Endpoint = string.Empty;
    }

    public IdempotencyEntryId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Key { get; private set; }

    public string Endpoint { get; private set; }

    /// <summary>
    /// The user whose request the answer is: only that user gets it replayed. Null on a row written before rows named a user, which
    /// replays to any caller until it expires.
    /// </summary>
    public Guid? UserId { get; private set; }

    /// <summary>The HTTP status the first request answered; null only on a legacy claim.</summary>
    public int? Status { get; private set; }

    /// <summary>The body the first request answered, which is what a repeat receives.</summary>
    public string? Body { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static IdempotencyEntry Answered(
        TenantId tenantId, Guid? userId, string key, string endpoint, int status, string body, DateTimeOffset now) =>
        new()
        {
            Id = IdempotencyEntryId.New(),
            TenantId = tenantId,
            UserId = userId,
            Key = key,
            Endpoint = endpoint,
            Status = status,
            Body = body,
            CreatedAt = now,
        };

    public bool IsExpired(DateTimeOffset now) => CreatedAt <= now - Lifetime;
}
