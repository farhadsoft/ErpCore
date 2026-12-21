using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Metadata.Domain;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>The record storage the service needs: find, add and save, with the concurrency conflict reported instead of thrown.</summary>
internal interface IRecordStore
{
    /// <summary>The record of the given entity and company, or null; tracked, so an update saves the change it makes.</summary>
    Task<Record?> FindAsync(string entity, Guid id, CancellationToken cancellationToken);

    /// <summary>Whether a record of that entity exists, for a reference field: row-level security keeps it inside the company.</summary>
    Task<bool> ExistsAsync(string entity, Guid id, CancellationToken cancellationToken);

    /// <summary>The first of <paramref name="values"/> a record of that entity holds under <paramref name="field"/>, or null.</summary>
    Task<string?> HeldValueAsync(
        string entity,
        string field,
        IReadOnlyCollection<string> values,
        CancellationToken cancellationToken);

    void Add(Record record);

    /// <summary>Saves the unit of work; false when another writer changed the same record first.</summary>
    Task<bool> SaveAsync(CancellationToken cancellationToken);

    /// <summary>A page of records matching the query, newest first by the query's own order; reads <paramref name="take"/> rows.</summary>
    Task<IReadOnlyList<Record>> QueryAsync(
        string entity,
        RecordQuerySpec spec,
        System.Text.Json.Nodes.JsonObject definition,
        int take,
        CancellationToken cancellationToken);
}

/// <summary>One record as the API presents it: the values of the fields in force, plus its version for the next write.</summary>
internal sealed record RecordView(
    Guid Id,
    int Version,
    System.Text.Json.Nodes.JsonObject Data,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool MarkedForDeletion = false);

/// <summary>A page of records and the cursor that continues after them (null on the last page).</summary>
internal sealed record RecordList(IReadOnlyList<RecordView> Items, string? NextCursor);

/// <summary>
/// A field in force: its key in a record's data, its type, the English label a reader sees as the column header, and the precision a
/// number or money field declares (null: the type's default).
/// </summary>
internal sealed record RecordField(string Name, string Type, string Label, int? Precision = null);
