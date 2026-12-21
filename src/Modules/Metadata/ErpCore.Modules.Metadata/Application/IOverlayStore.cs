using System.Text.Json.Nodes;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// The storage the overlay pipeline needs, implemented over the <c>metadata</c> schema. A write runs as one unit of work: the
/// caller locks the entity's head, decides, appends, and commits, so the staleness check and the append cannot interleave with
/// another writer.
/// </summary>
internal interface IOverlayStore
{
    /// <summary>The active version and its overlay document, without locking; <c>"{}"</c> when nothing is active.</summary>
    Task<OverlaySnapshot> ReadAsync(string entity, CancellationToken cancellationToken);

    /// <summary>
    /// The same read, holding the entity's head with <c>SELECT … FOR UPDATE</c> until the unit of work ends. A concurrent writer
    /// waits here and then sees the version that writer committed.
    /// </summary>
    Task<OverlaySnapshot> LockAsync(string entity, CancellationToken cancellationToken);

    /// <summary>
    /// Writes a new overlay version and makes it the active one, creating the entity's head on first use. Returns
    /// <see cref="ApplyOutcome.Stale"/> when the active version moved since the caller read it (another writer committed, or lost
    /// the race to create the head).
    /// </summary>
    Task<ApplyOutcome> AppendAsync(
        string entity,
        string document,
        DateTimeOffset now,
        Guid? userId,
        CancellationToken cancellationToken);

    /// <summary>Makes an existing version active (or the base definition, version 0). Writes no version row.</summary>
    Task<ApplyOutcome> ActivateAsync(string entity, int version, DateTimeOffset now, CancellationToken cancellationToken);

    Task CommitAsync(CancellationToken cancellationToken);

    Task RollbackAsync(CancellationToken cancellationToken);

    /// <summary>Every stored overlay document of the entity, oldest version first.</summary>
    Task<IReadOnlyList<string>> DocumentsAsync(string entity, CancellationToken cancellationToken);

    Task<OverlayVersions> VersionsAsync(string entity, CancellationToken cancellationToken);

    /// <summary>The company's own entities that have an active overlay: what the entity list shows and the limit counts.</summary>
    Task<IReadOnlyList<string>> ActiveCustomEntitiesAsync(CancellationToken cancellationToken);
}

/// <summary>One entity's active overlay: <c>Exists</c> is false until its first version is written.</summary>
internal sealed record OverlaySnapshot(bool Exists, int ActiveVersion, string Document)
{
    public static OverlaySnapshot None { get; } = new(false, 0, "{}");
}

/// <summary>The result of a write: stale when another writer moved the head first, else the version now active.</summary>
internal readonly record struct ApplyOutcome(bool Stale, int Version)
{
    public static ApplyOutcome Conflicted { get; } = new(true, 0);
}

internal sealed record OverlayVersionRow(int Version, int BasedOn, DateTimeOffset CreatedAt, Guid? CreatedBy, bool Active);

/// <summary>The version history of one entity, newest first as the API shows it.</summary>
internal sealed record OverlayVersions(int ActiveVersion, IReadOnlyList<OverlayVersionRow> Versions);

/// <summary>The active overlay document of one entity, as the Studio edits it.</summary>
internal sealed record OverlayView(int Version, JsonObject Overlay);

/// <summary>What a patch would produce: the effective definition and the patch that turns today's into it.</summary>
internal sealed record OverlayPreview(JsonObject Effective, JsonNode Diff);
