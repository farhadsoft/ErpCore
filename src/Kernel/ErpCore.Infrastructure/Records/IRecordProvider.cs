using System.Text.Json.Nodes;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Records;

/// <summary>
/// The storage of an entity a module keeps in its own tables instead of <c>metadata.records</c>: the module's definition names the
/// module in <c>source.module</c>, and the module registers exactly one provider for that entity. The generic API validates the
/// submitted values against the entity's definition first, then hands them to this provider, so a bound entity is still configured
/// and presented through metadata while its rows live where the business logic can use them.
/// </summary>
public interface IRecordProvider
{
    /// <summary>The base definition this provider serves, for example <c>customer</c>.</summary>
    string Entity { get; }

    /// <summary>The module permission that reads this entity, for example <c>parties.read</c>.</summary>
    string ReadPermission { get; }

    /// <summary>The module permission that writes this entity, for example <c>parties.write</c>.</summary>
    string WritePermission { get; }

    /// <summary>The row, or null when it does not exist in the current company.</summary>
    Task<RecordSnapshot?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Whether the row exists in the current company, for a reference field that points at it.</summary>
    Task<bool> ExistsAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// The first of <paramref name="values"/> that a row of this entity in the current company holds under the custom field
    /// <paramref name="field"/>, or null. The Studio asks before it removes an option of an enum field.
    /// </summary>
    Task<string?> HeldCustomValueAsync(string field, IReadOnlyCollection<string> values, CancellationToken ct);

    /// <summary>
    /// A page of rows matching the query, in the query's order, reading <paramref name="take"/> rows. <paramref name="fieldTypes"/>
    /// maps every active field name to its definition type, the same dictionary the table-backed query uses.
    /// </summary>
    Task<IReadOnlyList<RecordSnapshot>> QueryAsync(
        RecordQuerySpec spec,
        IReadOnlyDictionary<string, string> fieldTypes,
        int take,
        CancellationToken ct);

    /// <summary>Creates the row, or returns an error the generic API presents as a problem.</summary>
    Task<Result<RecordSnapshot>> CreateAsync(
        JsonObject data,
        IReadOnlyCollection<string> personalCustomFields,
        CancellationToken ct);

    /// <summary>Replaces the active values at <paramref name="version"/>; a stale version returns <c>metadata.record_stale</c>.</summary>
    Task<Result<RecordSnapshot>> UpdateAsync(
        Guid id,
        int version,
        JsonObject data,
        IReadOnlyCollection<string> personalCustomFields,
        CancellationToken ct);

    /// <summary>
    /// The names a file shows for a field that stores an internal id, keyed by that stored text, for example a group id to the group's
    /// name. Null, the default, means the field's values are written as stored.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>?> DisplayNamesAsync(string field, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, string>?>(null);
}

/// <summary>One row of a bound entity as the generic API presents it: the active values, plus the version for the next write.</summary>
public sealed record RecordSnapshot(
    Guid Id,
    int Version,
    JsonObject Data,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool MarkedForDeletion = false);
