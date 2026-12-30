using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Sales.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>One movement's origin as a refusal collects it: the product, what the movement carries, and when.</summary>
internal sealed record StockMove(Guid Product, Guid DocumentId, string? SourceKey, DateTimeOffset At);

/// <summary>The documents of one product the caller may see, newest first, and how many documents moved it in all.</summary>
internal sealed record ProductMoves(IReadOnlyList<MoveDocument> Documents, int Count);

/// <summary>
/// Names the documents behind stock movements, for a refusal (GH #1443) and for the movements list (decision 210). A number goes only
/// to who may read that kind of document: <c>inventory.read</c> for stock documents and counts, <c>sales.read</c> for invoices and
/// credit notes. A refusal only counts a movement no document stands behind, such as one posted by a source key alone, and its caller
/// has refused a member limited to shops already: the opening routes do. The list asks only about movements its caller sees.
/// </summary>
internal sealed class StockMoveDocuments(ISalesDocumentNumbers salesNumbers, ITenantAccessResolver access, TenantContext tenant)
{
    /// <summary>How many documents of one product are named; the rest are counted.</summary>
    public const int Named = 5;

    private sealed record Header(StockDocumentId Id, string Kind, string? Number, Guid? ReversalDocumentId);

    private const string Stock = "stock";

    private const string Count = "count";

    private const string Invoice = SalesDocumentKinds.Invoice;

    private const string CreditNote = SalesDocumentKinds.CreditNote;

    private const string Other = "other";

    private static readonly (string Prefix, string Source)[] Sources =
        [("inventory:count:", Count), ("sales:invoice:", Invoice), ("sales:credit:", CreditNote)];

    public async Task<IReadOnlyDictionary<Guid, ProductMoves>> NameAsync(
        InventoryDbContext db,
        IReadOnlyCollection<StockMove> moves,
        CancellationToken cancellationToken)
    {
        var ids = moves.Select(move => new StockDocumentId(move.DocumentId)).Distinct().ToList();
        var headers = (await db.Documents.AsNoTracking()
                .Where(document => ids.Contains(document.Id))
                .Select(document => new Header(document.Id, document.Kind, document.Number, document.ReversalDocumentId))
                .ToListAsync(cancellationToken))
            .ToDictionary(document => document.Id.Value);
        var sees = await SeesAsync(cancellationToken);

        var picked = moves
            .GroupBy(move => move.Product)
            .Select(product =>
            {
                var documents = product
                    .Select(move => (Document: OriginOf(move, headers.ContainsKey(move.DocumentId)), move.At))
                    .GroupBy(move => move.Document)
                    .Select(document => (document.Key.Source, document.Key.Id, At: document.Max(move => move.At)))
                    .OrderByDescending(document => document.At)
                    .ThenByDescending(document => document.Id)
                    .ToList();
                var seen = documents
                    .Where(document => sees(document.Source))
                    .Take(Named)
                    .Select(document => (document.Source, document.Id))
                    .ToList();
                return (Product: product.Key, Seen: seen, documents.Count);
            })
            .ToList();

        var named = picked.SelectMany(product => product.Seen).Distinct().ToList();
        var numbers = await NumbersAsync(db, named, headers, cancellationToken);

        return picked.ToDictionary(
            product => product.Product,
            product => new ProductMoves(
                [.. product.Seen.Where(numbers.ContainsKey).Select(document => numbers[document])],
                product.Count));
    }

    /// <summary>
    /// The document of each movement that has one with a number the caller may see, by movement id. A cancellation's movements are
    /// filed under an id of their own, and name the document that was cancelled.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, MoveDocument>> OfMovementsAsync(
        InventoryDbContext db,
        IReadOnlyCollection<(Guid Movement, StockMove Move)> movements,
        CancellationToken cancellationToken)
    {
        var ids = movements.Select(movement => movement.Move.DocumentId).Distinct().ToList();
        var documentIds = ids.Select(id => new StockDocumentId(id)).ToList();
        var reversalIds = ids.Select(id => (Guid?)id).ToList();
        var found = await db.Documents.AsNoTracking()
            .Where(document => documentIds.Contains(document.Id) || reversalIds.Contains(document.ReversalDocumentId))
            .Select(document => new Header(document.Id, document.Kind, document.Number, document.ReversalDocumentId))
            .ToListAsync(cancellationToken);
        var headers = found.ToDictionary(document => document.Id.Value);
        var cancelled = found.Where(document => document.ReversalDocumentId != null)
            .ToDictionary(document => document.ReversalDocumentId!.Value, document => document.Id.Value);
        var sees = await SeesAsync(cancellationToken);

        var origins = movements
            .Select(movement => (
                movement.Movement,
                Document: cancelled.TryGetValue(movement.Move.DocumentId, out var original)
                    ? (Source: Stock, Id: original)
                    : OriginOf(movement.Move, headers.ContainsKey(movement.Move.DocumentId))))
            .Where(origin => sees(origin.Document.Source))
            .ToList();
        var numbers = await NumbersAsync(db, origins.Select(origin => origin.Document).Distinct().ToList(), headers, cancellationToken);

        return origins
            .Where(origin => numbers.ContainsKey(origin.Document))
            .ToDictionary(origin => origin.Movement, origin => numbers[origin.Document]);
    }

    private async Task<Func<string, bool>> SeesAsync(CancellationToken cancellationToken)
    {
        var seesStock = await AuthorizationSetup.HasPermissionAsync(access, tenant, InventoryPermissions.Read, cancellationToken);
        var seesSales = await AuthorizationSetup.HasPermissionAsync(access, tenant, SalesPermissions.Read, cancellationToken);
        return source => source switch
        {
            Stock or Count => seesStock,
            Invoice or CreditNote => seesSales,
            _ => false,
        };
    }

    /// <summary>The numbers of the documents asked about; one without a number is left out.</summary>
    private async Task<Dictionary<(string Source, Guid Id), MoveDocument>> NumbersAsync(
        InventoryDbContext db,
        IReadOnlyCollection<(string Source, Guid Id)> named,
        IReadOnlyDictionary<Guid, Header> headers,
        CancellationToken cancellationToken)
    {
        var numbers = new Dictionary<(string Source, Guid Id), MoveDocument>();
        foreach (var (source, id) in named.Where(document => document.Source == Stock))
        {
            if (headers[id] is { Number: { } number } header)
            {
                numbers[(source, id)] = new MoveDocument(header.Kind, id, number);
            }
        }

        var countIds = named.Where(document => document.Source == Count).Select(document => new StockCountId(document.Id)).ToList();
        if (countIds.Count > 0)
        {
            var counts = await db.Counts.AsNoTracking()
                .Where(count => countIds.Contains(count.Id) && count.Number != null)
                .Select(count => new { count.Id, count.Number })
                .ToListAsync(cancellationToken);
            foreach (var count in counts)
            {
                numbers[(Count, count.Id.Value)] = new MoveDocument(Count, count.Id.Value, count.Number!);
            }
        }

        var sales = named.Where(document => document.Source is Invoice or CreditNote).ToList();
        if (sales.Count > 0)
        {
            var found = await salesNumbers.FindAsync(sales.Select(document => document.Id).ToList(), cancellationToken);
            foreach (var (source, id) in sales)
            {
                if (found.TryGetValue(id, out var number))
                {
                    numbers[(source, id)] = new MoveDocument(source, id, number);
                }
            }
        }

        return numbers;
    }

    private static (string Source, Guid Id) OriginOf(StockMove move, bool hasHeader)
    {
        if (!hasHeader && move.SourceKey is { } key)
        {
            foreach (var (prefix, source) in Sources)
            {
                if (key.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParse(key.AsSpan(prefix.Length), out var id))
                {
                    return (source, id);
                }
            }
        }

        return (hasHeader ? Stock : Other, move.DocumentId);
    }
}
