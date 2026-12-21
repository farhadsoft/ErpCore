using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Metadata.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Metadata.Infrastructure;

/// <summary>The <c>metadata.records</c> table: the values of every entity a company keeps in its metadata.</summary>
internal sealed class RecordStore(MetadataDbContext db) : IRecordStore
{
    /// <summary>
    /// Every column the <see cref="Record"/> entity maps, so EF can materialize the row; the record list pins its filters and sorts to
    /// <c>data</c>, <c>version</c>, <c>created_at</c> and <c>updated_at</c>, which is the shape every record source shares.
    /// </summary>
    private const string Source =
        "SELECT id, tenant_id, entity, data, version, created_at, updated_at, created_by, updated_by FROM metadata.records WHERE entity = @entity";

    public Task<Record?> FindAsync(string entity, Guid id, CancellationToken cancellationToken) =>
        db.Records.FirstOrDefaultAsync(
            record => record.Entity == entity && record.Id == new RecordId(id),
            cancellationToken);

    public Task<bool> ExistsAsync(string entity, Guid id, CancellationToken cancellationToken) =>
        db.Records.AnyAsync(
            record => record.Entity == entity && record.Id == new RecordId(id),
            cancellationToken);

    public async Task<string?> HeldValueAsync(
        string entity,
        string field,
        IReadOnlyCollection<string> values,
        CancellationToken cancellationToken)
    {
        string[] wanted = [.. values];
        return await db.Database.SqlQuery<string>($"""
            SELECT data ->> {field} AS "Value" FROM metadata.records
             WHERE entity = {entity} AND data ->> {field} = ANY({wanted})
            """).FirstOrDefaultAsync(cancellationToken);
    }

    public void Add(Record record) => db.Records.Add(record);

    public async Task<IReadOnlyList<Record>> QueryAsync(
        string entity,
        RecordQuerySpec spec,
        JsonObject definition,
        int take,
        CancellationToken cancellationToken)
    {
        var types = definition["fields"]!.AsArray().OfType<JsonObject>()
            .ToDictionary(
                field => field["name"]!.GetValue<string>(),
                field => field["type"]!.GetValue<string>(),
                StringComparer.Ordinal);

        var (sql, parameters) = RecordSql.Build(
            Source,
            [new NpgsqlParameter("entity", entity)],
            spec,
            types,
            take);

        return await db.Records
            .FromSqlRaw(sql, parameters)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another writer saved a newer version of the row; the caller reports it as stale, not as a crash.
            db.ChangeTracker.Clear();
            return false;
        }
    }
}
