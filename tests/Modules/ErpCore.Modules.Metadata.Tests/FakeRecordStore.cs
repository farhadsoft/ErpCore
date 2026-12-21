using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Metadata.Application;
using Record = ErpCore.Modules.Metadata.Domain.Record;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// The record store as the overlay pipeline sees it: it only asks whether a record holds one of the options being removed, so
/// <see cref="Held"/> is the values records hold, and <see cref="Asked"/> what the pipeline asked about.
/// </summary>
internal sealed class FakeRecordStore : IRecordStore
{
    public HashSet<string> Held { get; } = new(StringComparer.Ordinal);

    public List<string> Asked { get; } = [];

    public Task<string?> HeldValueAsync(
        string entity,
        string field,
        IReadOnlyCollection<string> values,
        CancellationToken cancellationToken)
    {
        Asked.Add($"{entity}.{field}: {string.Join(',', values.Order(StringComparer.Ordinal))}");
        return Task.FromResult(values.FirstOrDefault(Held.Contains));
    }

    public Task<Record?> FindAsync(string entity, Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> ExistsAsync(string entity, Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

    public void Add(Record record) => throw new NotSupportedException();

    public Task<bool> SaveAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<Record>> QueryAsync(
        string entity,
        RecordQuerySpec spec,
        JsonObject definition,
        int take,
        CancellationToken cancellationToken) => throw new NotSupportedException();
}
