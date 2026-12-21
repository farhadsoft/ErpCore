namespace ErpCore.Modules.Audit.Application;

/// <summary>
/// The audit trail of the current company, newest first: by <c>occurred_at</c>, then by id, so a page boundary never splits or repeats
/// rows that share a moment. The row-level policy keeps it to that company.
/// </summary>
internal interface IAuditQuery
{
    Task<AuditPage> ListAsync(AuditFilter filter, AuditCursor? after, int take, CancellationToken cancellationToken);
}

/// <summary>
/// What a reader narrows the trail to. Every part is optional; <see cref="From"/> is inclusive and <see cref="To"/> exclusive, so two
/// adjacent ranges never count a row twice.
/// </summary>
internal sealed record AuditFilter(
    string? EntityType = null,
    string? EntityId = null,
    Guid? UserId = null,
    string? Action = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null);

/// <summary>The last row of a page: the next page starts strictly after it.</summary>
internal readonly record struct AuditCursor(DateTimeOffset OccurredAt, Guid Id);

internal sealed record AuditPage(IReadOnlyList<AuditEntryView> Items, AuditCursor? Next);

/// <summary>One row as the API returns it.</summary>
internal sealed record AuditEntryView(
    Guid Id,
    string EntityType,
    string EntityId,
    string Action,
    IReadOnlyList<AuditChangeView> Changes,
    Guid? UserId,
    DateTimeOffset OccurredAt,
    string? CorrelationId);

/// <summary>One changed field. A created row has no <see cref="Old"/>, a deleted one no <see cref="New"/>.</summary>
internal sealed record AuditChangeView(string Field, string? Old, string? New);
