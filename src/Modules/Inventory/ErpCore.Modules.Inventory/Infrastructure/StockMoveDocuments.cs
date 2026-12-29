using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Sales.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>One movement's origin as a refusal collects it: the product, what the movement carries, and when.</summary>
internal sealed record StockMove(Guid Product, Guid DocumentId, string? SourceKey, DateTimeOffset At);

/// <summary>A document a refusal names. <see cref="Kind"/> is a stock document's kind, <c>count</c>, <c>invoice</c> or <c>credit_note</c>.</summary>
internal sealed record MoveDocument(string Kind, Guid Id, string Number);

/// <summary>The documents of one product the caller may see, newest first, and how many documents moved it in all.</summary>
internal sealed record ProductMoves(IReadOnlyList<MoveDocument> Documents, int Count);

/// <summary>
/// Names the documents that moved a product's stock, for a refusal (GH #1443). A number goes only to who may read that kind of
/// document: <c>inventory.read</c> for stock documents and counts, <c>sales.read</c> for invoices and credit notes. A movement no
/// document stands behind, such as one posted by a source key alone, is only counted. The caller has refused a member limited to
/// shops already: the opening routes do.
/// </summary>
internal sealed class StockMoveDocuments(ISalesInvoiceQuery invoices, ITenantAccessResolver access, TenantContext tenant)
{
    /// <summary>How many documents of one product are named; the rest are counted.</summary>
    public const int Named = 5;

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
                .Select(document => new { document.Id, document.Kind, document.Number })
                .ToListAsync(cancellationToken))
            .ToDictionary(document => document.Id.Value);
        var seesStock = await AuthorizationSetup.HasPermissionAsync(access, tenant, InventoryPermissions.Read, cancellationToken);
        var seesSales = await AuthorizationSetup.HasPermissionAsync(access, tenant, SalesPermissions.Read, cancellationToken);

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
                    .Where(document => document.Source switch
                    {
                        Stock or Count => seesStock,
                        Invoice or CreditNote => seesSales,
                        _ => false,
                    })
                    .Take(Named)
                    .Select(document => (document.Source, document.Id))
                    .ToList();
                return (Product: product.Key, Seen: seen, documents.Count);
            })
            .ToList();

        var named = picked.SelectMany(product => product.Seen).Distinct().ToList();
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

        var invoiceIds = named.Where(document => document.Source == Invoice).Select(document => document.Id).ToList();
        if (invoiceIds.Count > 0)
        {
            foreach (var invoice in await invoices.GetManyAsync(invoiceIds, cancellationToken))
            {
                numbers[(Invoice, invoice.InvoiceId)] = new MoveDocument(Invoice, invoice.InvoiceId, invoice.Number);
            }
        }

        var noteIds = named.Where(document => document.Source == CreditNote).Select(document => document.Id).ToHashSet();
        if (noteIds.Count > 0)
        {
            // The query has no read of credit notes by id: the posted documents are read once, on this refusal only.
            foreach (var note in await invoices.PostedAsync(from: null, until: null, cancellationToken))
            {
                if (noteIds.Contains(note.Id) && note.Number is { } number)
                {
                    numbers[(CreditNote, note.Id)] = new MoveDocument(CreditNote, note.Id, number);
                }
            }
        }

        return picked.ToDictionary(
            product => product.Product,
            product => new ProductMoves(
                [.. product.Seen.Where(numbers.ContainsKey).Select(document => numbers[document])],
                product.Count));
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
