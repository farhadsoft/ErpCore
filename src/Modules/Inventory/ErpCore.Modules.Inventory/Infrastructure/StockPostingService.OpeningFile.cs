using ErpCore.Modules.Inventory.Application.OpeningFile;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The stock of an opening file, for <see cref="OpeningStockImportService"/>, which owns the transaction. Its steps run in the order of
/// every other posting: the balance locks of the whole file first, sorted by warehouse and then product, then the reads that decide, and
/// the document numbers last. A number taken before a lock would deadlock with a posting that holds the lock and waits for the number.
/// </summary>
internal sealed partial class StockPostingService
{
    /// <summary>
    /// Locks the balances of the rows, one per warehouse and product, whatever values the rows name. A row without stock is locked only when the balance exists: a lock
    /// creates the balance it does not find, and such a row must not leave an empty one behind.
    /// </summary>
    internal async Task<IReadOnlyDictionary<(Guid Warehouse, Guid Product), StockBalance>> LockOpeningAsync(
        IReadOnlyList<OpeningFileRow> rows,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        var known = new HashSet<(Guid Warehouse, Guid Product)>();
        if (rows.Where(row => row.Quantity == 0).ToList() is { Count: > 0 } empty)
        {
            var warehouses = empty.Select(row => new WarehouseId(row.Pair.Warehouse)).Distinct().ToList();
            var products = empty.Select(row => row.Pair.Product).Distinct().ToList();
            var found = await db.Balances.AsNoTracking()
                .Where(balance => warehouses.Contains(balance.WarehouseId) && products.Contains(balance.ProductId))
                .Select(balance => new { balance.WarehouseId, balance.ProductId })
                .ToListAsync(cancellationToken);
            known.UnionWith(found.Select(balance => (balance.WarehouseId.Value, balance.ProductId)));
        }

        // The same order as every posting takes them (Touched).
        return await LockAsync(
            [
                .. rows.Where(row => row.Quantity > 0 || known.Contains(row.Pair))
                    .Select(row => row.Pair)
                    .Distinct()
                    .OrderBy(pair => pair.Warehouse)
                    .ThenBy(pair => pair.Product),
            ],
            tenantId,
            cancellationToken);
    }

    /// <summary>
    /// The books of the rows as a file of <paramref name="asOf"/> sees them: see <see cref="OpeningBook"/>. A load reads them under the
    /// locks of the rows' balances.
    /// </summary>
    internal async Task<OpeningStockState> OpeningStateAsync(
        IReadOnlyList<OpeningFileRow> rows,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var warehouses = rows.Select(row => new WarehouseId(row.Pair.Warehouse)).Distinct().ToList();
        var products = rows.Select(row => row.Pair.Product).Distinct().ToList();
        var openings = await OpeningsAsync(warehouses, cancellationToken);
        var moved = await BooksAsync(warehouses, products, openings, asOf, cancellationToken);
        var counted = await CountedAsync(warehouses, products, asOf, cancellationToken);
        var expected = (await NotReceivedAsync(warehouses, products, asOf, cancellationToken))
            .Select(row => (row.Warehouse, row.Product, row.Characteristic))
            .ToHashSet();
        var opened = await OpenedAsync(openings, products, cancellationToken);

        var movedByProduct = moved.ToLookup(sum => (sum.Key.Warehouse, sum.Key.Product), sum => sum.Value);
        var books = new Dictionary<(Guid Warehouse, Guid Product, Guid? Characteristic), OpeningBook>();
        foreach (var key in rows.Select(row => row.Key).Distinct())
        {
            var (warehouse, product, value) = key;
            var pair = (warehouse, product);
            var all = movedByProduct[pair].ToList();

            // A row without a value is about the product as a whole.
            var own = value is null ? all : moved.TryGetValue(key, out var sum) ? [sum] : [];
            var held = opened[pair].ToList();
            var ownHeld = value is null ? held : held.Where(opening => opening.Characteristic == value).ToList();
            var book = own.Sum(sum => sum.Book);
            var holdsWithoutValue = moved.GetValueOrDefault((warehouse, product, null))?.Book is { } unnamed && unnamed != 0;
            var expectsWithoutValue = expected.Contains((warehouse, product, null));
            books[key] = new OpeningBook(
                book,
                all.Sum(sum => sum.BookCost),
                own.Sum(sum => sum.Total) - book,
                all.Max(sum => sum.LastDate),
                Latest(ownHeld),
                ownHeld.Any(opening => opening.Date > asOf),
                counted.Contains(pair),
                value is null
                    ? expected.Any(piece => (piece.Warehouse, piece.Product) == pair)
                    : expected.Contains(key) || expectsWithoutValue)
            {
                ProductQuantity = all.Sum(sum => sum.Book),
                OpeningWithoutValue = Latest([.. held.Where(opening => opening.Characteristic is null)]),
                HasNoValue = value is not null && holdsWithoutValue,
                HoldsWithoutValue = holdsWithoutValue,
                ExpectsWithoutValue = expectsWithoutValue,
            };
        }

        return new OpeningStockState(books);

        static LiveOpening? Latest(IReadOnlyList<OpeningHeld> held) =>
            held.MaxBy(opening => opening.PostedAt) is { } latest
                ? new LiveOpening(latest.DocumentId, latest.Number, latest.Date, latest.UnitCost)
                : null;
    }

    /// <summary>
    /// What the book holds at <paramref name="asOf"/> in the warehouses the file names, of products it does not name for them: the first
    /// of them by warehouse and product code, and how many there are. Goods that came only from openings of that same date are left out:
    /// one warehouse may be loaded in several files, and an earlier one has said how many there are.
    /// </summary>
    internal async Task<(IReadOnlyList<OpeningUnnamed> First, int Count)> UnnamedAsync(
        IReadOnlyList<OpeningFileRow> rows,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        // A bad row names its product too: it is not one the file left out. A row without a value names all of the product's.
        var placed = rows.Where(row => row.Warehouse is not null && row.Product is not null).ToList();
        var namedWhole = placed.Where(row => row.Errors.Count > 0 || row.CharacteristicId is null).Select(row => row.Pair).ToHashSet();
        var namedValues = placed.Where(row => row.CharacteristicId is not null).Select(row => row.Key).ToHashSet();
        var codes = rows.Where(row => row.Warehouse is not null)
            .Select(row => row.Warehouse!)
            .DistinctBy(warehouse => warehouse.Id)
            .ToDictionary(warehouse => warehouse.Id, warehouse => warehouse.Code);
        var warehouses = codes.Keys.Select(id => new WarehouseId(id)).ToList();
        var openings = await OpeningsAsync(warehouses, cancellationToken);
        var books = await BooksAsync(warehouses, asked: null, openings, asOf, cancellationToken);
        var left = books
            .Where(book => book.Value.Book != 0m
                && book.Value.MovedOtherwise
                && !namedWhole.Contains((book.Key.Warehouse, book.Key.Product))
                && !namedValues.Contains(book.Key))
            .ToList();
        var known = await products.GetManyAsync(left.Select(book => book.Key.Product).Distinct().ToList(), cancellationToken);
        var values = await characteristics.GetAsync(
            left.Select(book => book.Key.Characteristic).OfType<Guid>().Distinct().ToList(), cancellationToken);

        return (
            [
                .. left
                    .Select(book => new OpeningUnnamed(
                        codes[book.Key.Warehouse],
                        known.GetValueOrDefault(book.Key.Product)?.Code,
                        known.GetValueOrDefault(book.Key.Product)?.Name,
                        book.Value.Book,
                        book.Key.Characteristic is { } value ? values.GetValueOrDefault(value)?.Value : null))
                    .OrderBy(product => product.WarehouseCode, StringComparer.Ordinal)
                    .ThenBy(product => product.ProductCode, StringComparer.Ordinal)
                    .ThenBy(product => product.Characteristic, StringComparer.Ordinal)
                    .Take(OpeningFileReader.Limits.Rows),
            ],
            left.Count);
    }

    /// <summary>The opening documents of the warehouses, the cancelled ones too.</summary>
    private async Task<OpeningDocuments> OpeningsAsync(List<WarehouseId> warehouses, CancellationToken cancellationToken)
    {
        var documents = await db.Documents.AsNoTracking()
            .Where(document => document.Kind == StockMovementKinds.Opening && warehouses.Contains(document.WarehouseId))
            .Select(document => new
            {
                document.Id,
                document.Number,
                document.DocumentDate,
                document.PostedAt,
                document.ReversalDocumentId,
                document.CancelledAt,
            })
            .ToListAsync(cancellationToken);

        // A cancelled opening and its reversal took each other back and count for nothing, as in MovedAsync.
        var cancelled = documents.Where(document => document.CancelledAt is not null).ToList();
        return new OpeningDocuments(
            documents
                .Where(document => document.CancelledAt is null)
                .ToDictionary(
                    document => document.Id.Value,
                    document => new OpeningHeader(document.Number, document.DocumentDate, document.PostedAt!.Value)),
            [
                .. cancelled.Select(document => document.Id.Value),
                .. cancelled.Select(document => document.ReversalDocumentId!.Value),
                .. await CancelledReceiptIdsAsync(warehouses, cancellationToken),
            ]);
    }

    /// <summary>
    /// Per warehouse, product and value, what moved: the book at <paramref name="asOf"/> (the movements dated before it and every live opening),
    /// everything, the newest date, and whether the book has a movement that is not of an opening of that very date. <paramref name="asked"/> is null for all of them.
    /// </summary>
    private async Task<Dictionary<(Guid Warehouse, Guid Product, Guid? Characteristic), OpeningSum>> BooksAsync(
        List<WarehouseId> warehouses,
        List<Guid>? asked,
        OpeningDocuments openings,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var live = openings.Live.Keys.ToList();
        var sameDate = openings.Live.Where(opening => opening.Value.Date == asOf).Select(opening => opening.Key).ToList();
        var ignored = openings.Cancelled;
        var start = new DateTimeOffset(asOf.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var movements = db.Movements.AsNoTracking()
            .Where(movement => warehouses.Contains(movement.WarehouseId) && !ignored.Contains(movement.DocumentId));
        if (asked is not null)
        {
            movements = movements.Where(movement => asked.Contains(movement.ProductId));
        }

        // A movement from before movements had dates is dated by its instant.
        var sums = await movements
            .GroupBy(movement => new { movement.WarehouseId, movement.ProductId, movement.CharacteristicId })
            .Select(group => new
            {
                group.Key.WarehouseId,
                group.Key.ProductId,
                group.Key.CharacteristicId,
                Total = group.Sum(movement => movement.Quantity),
                Book = group.Sum(movement => live.Contains(movement.DocumentId)
                    || (movement.MovementDate != null ? movement.MovementDate < asOf : movement.OccurredAt < start)
                        ? movement.Quantity
                        : 0m),
                BookCost = group.Sum(movement => live.Contains(movement.DocumentId)
                    || (movement.MovementDate != null ? movement.MovementDate < asOf : movement.OccurredAt < start)
                        ? movement.TotalCost
                        : 0m),
                LastDate = group.Max(movement => movement.MovementDate),
                Otherwise = group.Sum(movement => !sameDate.Contains(movement.DocumentId)
                    && (live.Contains(movement.DocumentId)
                        || (movement.MovementDate != null ? movement.MovementDate < asOf : movement.OccurredAt < start))
                        ? 1
                        : 0),
            })
            .ToListAsync(cancellationToken);

        return sums.ToDictionary(
            sum => (sum.WarehouseId.Value, sum.ProductId, sum.CharacteristicId),
            sum => new OpeningSum(sum.Total, sum.Book, sum.BookCost, sum.LastDate, sum.Otherwise > 0));
    }

    /// <summary>The lines of the live openings for these products, by warehouse and product.</summary>
    private async Task<ILookup<(Guid Warehouse, Guid Product), OpeningHeld>> OpenedAsync(
        OpeningDocuments openings,
        List<Guid> asked,
        CancellationToken cancellationToken)
    {
        var live = openings.Live.Keys.ToList();
        var lines = await db.Movements.AsNoTracking()
            .Where(movement => live.Contains(movement.DocumentId) && asked.Contains(movement.ProductId))
            .Select(movement => new
            {
                movement.DocumentId,
                movement.WarehouseId,
                movement.ProductId,
                movement.CharacteristicId,
                movement.UnitCost,
            })
            .ToListAsync(cancellationToken);

        return lines.ToLookup(
            line => (line.WarehouseId.Value, line.ProductId),
            line =>
            {
                var header = openings.Live[line.DocumentId];
                return new OpeningHeld(
                    line.DocumentId, header.Number, header.Date, header.PostedAt, line.CharacteristicId, line.UnitCost);
            });
    }

    /// <summary>
    /// The pairs a posted count of that date or later has a line for. The count lines are read, not the movements: a count that matched
    /// posted none.
    /// </summary>
    private async Task<HashSet<(Guid Warehouse, Guid Product)>> CountedAsync(
        List<WarehouseId> warehouses,
        List<Guid> asked,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var lines = await (
                from line in db.CountLines
                join count in db.Counts on line.StockCountId equals count.Id
                where warehouses.Contains(count.WarehouseId) && count.PostedAt != null && asked.Contains(line.ProductId)
                    && (count.DocumentDate == null || count.DocumentDate >= asOf)
                select new { count.WarehouseId, line.ProductId, count.DocumentDate, count.PostedAt })
            .ToListAsync(cancellationToken);
        if (lines.Count == 0)
        {
            return [];
        }

        // A count from before documents had dates counts on the company's day of its posting.
        var timeZone = (await profiles.GetCurrentAsync(cancellationToken))?.TimeZone
            ?? throw new InvalidOperationException("The company of the request has no profile.");
        return lines
            .Where(line => (line.DocumentDate ?? CompanyTime.Today(line.PostedAt!.Value, timeZone)) >= asOf)
            .Select(line => (line.WarehouseId.Value, line.ProductId))
            .ToHashSet();
    }

    /// <summary>
    /// The products and values with a piece that was sent to the warehouse before <paramref name="asOf"/> and was not taken in before it, so it may lie
    /// there unrecorded. A piece recorded as returned or lost never arrives and is not waited for. Only a transfer whose receiving is
    /// confirmed has pieces on the way; a transfer posted in one step is in the target's book from the day it was sent.
    /// </summary>
    private async Task<List<(Guid Warehouse, Guid Product, Guid? Characteristic, Guid Document, DateTimeOffset SentAt)>> NotReceivedAsync(
        List<WarehouseId> warehouses,
        List<Guid> asked,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var targets = warehouses.Select(warehouse => (WarehouseId?)warehouse).ToList();
        var transfers = await db.Documents.AsNoTracking()
            .Where(document => document.Kind == StockMovementKinds.Transfer
                && document.TransitState != null
                && targets.Contains(document.TargetWarehouseId)
                && document.DocumentDate < asOf)
            .Select(document => new { document.Id, document.TargetWarehouseId })
            .ToListAsync(cancellationToken);
        if (transfers.Count == 0)
        {
            return [];
        }

        var documentIds = transfers.Select(transfer => transfer.Id).ToList();
        var movementDocuments = documentIds.Select(id => id.Value).ToList();
        var sent = await db.Movements.AsNoTracking()
            .Where(movement => movementDocuments.Contains(movement.DocumentId)
                && movement.Kind == StockMovementKinds.Transfer
                && movement.Quantity < 0
                && asked.Contains(movement.ProductId))
            .Select(movement => new
            {
                movement.Id,
                movement.DocumentId,
                movement.ProductId,
                movement.CharacteristicId,
                movement.Quantity,
                movement.OccurredAt,
            })
            .ToListAsync(cancellationToken);
        var closed = await (
                from row in db.TransferReceiptLines.AsNoTracking()
                join receipt in db.TransferReceipts.AsNoTracking() on row.ReceiptId equals receipt.Id
                where documentIds.Contains(receipt.DocumentId) && row.SentMovementId != null
                select new { row.SentMovementId, row.Outcome, row.Quantity, receipt.ReceiptDate })
            .ToListAsync(cancellationToken);

        // Taken in counts only before the date; returned or written off counts whenever it was recorded.
        var gone = closed
            .Where(row => TransferOutcomes.Closing.Contains(row.Outcome)
                && (row.Outcome is not (TransferOutcomes.Good or TransferOutcomes.DamagedIn) || row.ReceiptDate < asOf))
            .ToLookup(row => row.SentMovementId!.Value, row => row.Quantity);
        var target = transfers.ToDictionary(transfer => transfer.Id.Value, transfer => transfer.TargetWarehouseId!.Value.Value);
        return sent
            .Where(movement => -movement.Quantity > gone[movement.Id].Sum())
            .Select(movement => (
                target[movement.DocumentId], movement.ProductId, movement.CharacteristicId, movement.DocumentId, movement.OccurredAt))
            .ToList();
    }

    /// <summary>
    /// Posts one opening document per warehouse, in the order the file first names them and with what each row adds as its lines, dated
    /// the file's date; a line's movement takes the product's last movement date when that is later, so no cost is put before what has
    /// already moved at it. The rows are new ones whose balances are locked. Adds the headers, movements, parts and balances to the
    /// context and returns the events; nothing is saved here.
    /// </summary>
    internal async Task<Result<(IReadOnlyList<OpeningFileDocument> Documents, IReadOnlyList<StockMoved> Events)>> PostOpeningFileAsync(
        IReadOnlyList<OpeningCheckedRow> rows,
        IReadOnlyDictionary<(Guid Warehouse, Guid Product), StockBalance> balances,
        OpeningFilePosting posting,
        CancellationToken cancellationToken)
    {
        var documents = new List<OpeningFileDocument>();
        var events = new List<StockMoved>(rows.Count);
        var movements = new List<StockMovement>(rows.Count);

        // A product that has moved may be split by goods state; what is added is New.
        var rules = await RulesAsync(posting.TenantId, cancellationToken);
        var parts = await PartsAsync([.. rows.Select(row => row.Row.Pair)], posting.TenantId, rules, cancellationToken);

        foreach (var lines in rows.GroupBy(row => row.Row.Pair.Warehouse))
        {
            // Opening stock is numbered in the year it is posted in, whatever its date.
            var number = await TakeNumberAsync(
                StockDocumentSeries.Of(StockMovementKinds.Opening),
                CompanyTime.Today(posting.Now, posting.TimeZone).Year,
                cancellationToken);
            if (number.IsFailure)
            {
                return Result.Failure<(IReadOnlyList<OpeningFileDocument>, IReadOnlyList<StockMoved>)>(number.Error!);
            }

            var id = StockDocumentId.New();
            var warehouse = new WarehouseId(lines.Key);
            var lineNo = 0;
            var total = 0m;
            foreach (var row in lines)
            {
                var product = row.Row.Pair.Product;
                var balance = balances[row.Row.Pair];
                var (after, cost) = StockCosting.Receive(balance.State, row.Added, row.Row.UnitCost);
                parts.Move(balance, row.Row.CharacteristicId, state: null, row.Added);
                balance.Apply(after);
                total += cost;

                var date = row.Book.LastMovement is { } last && last > posting.AsOf ? last : posting.AsOf;
                var occurredAt = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                var movement = StockMovement.Create(
                    posting.TenantId,
                    id.Value,
                    ++lineNo,
                    StockMovementKinds.Opening,
                    warehouse,
                    product,
                    row.Added,
                    row.Row.UnitCost,
                    cost,
                    occurredAt,
                    date,
                    sourceKey: null,
                    tenant.UserId,
                    characteristicId: row.Row.CharacteristicId);
                db.Movements.Add(movement);
                movements.Add(movement);
                events.Add(new StockMoved(
                    movement.Id.Value,
                    posting.TenantId,
                    id.Value,
                    movement.Kind,
                    warehouse.Value,
                    movement.ProductId,
                    movement.Quantity,
                    new Money(cost, posting.Currency),
                    occurredAt,
                    SourceKey: null,
                    tenant.UserId,
                    date));
            }

            db.Documents.Add(StockDocument.CreatePosted(
                id,
                posting.TenantId,
                StockMovementKinds.Opening,
                number.Value,
                posting.AsOf,
                warehouse,
                targetWarehouseId: null,
                tenant.UserId,
                posting.Now,
                posting.EmployeeId,
                posting.EmployeeName,
                supplierId: null,
                supplierName: null,
                supplierDocumentNumber: null,
                comment: null));
            documents.Add(new OpeningFileDocument(id.Value, number.Value, warehouse.Value, lines.First().Row.Warehouse!.Code, lineNo, total));
        }

        // What is added lands on stock that may hold much already.
        return FitsColumns(movements, balances.Values, parts)
            ? Result.Success<(IReadOnlyList<OpeningFileDocument>, IReadOnlyList<StockMoved>)>((documents, events))
            : Result.Failure<(IReadOnlyList<OpeningFileDocument>, IReadOnlyList<StockMoved>)>(StockLimits.BalanceOutOfRange());
    }

    /// <summary>The opening documents of some warehouses: the live ones by id, and the ids whose movements count for nothing.</summary>
    private sealed record OpeningDocuments(IReadOnlyDictionary<Guid, OpeningHeader> Live, List<Guid> Cancelled);

    private sealed record OpeningHeader(string? Number, DateOnly Date, DateTimeOffset PostedAt);

    private sealed record OpeningHeld(
        Guid DocumentId, string? Number, DateOnly Date, DateTimeOffset PostedAt, Guid? Characteristic, decimal UnitCost);

    private sealed record OpeningSum(decimal Total, decimal Book, decimal BookCost, DateOnly? LastDate, bool MovedOtherwise);
}

/// <summary>What the documents of one opening file share.</summary>
internal sealed record OpeningFilePosting(
    TenantId TenantId,
    Currency Currency,
    string TimeZone,
    DateOnly AsOf,
    DateTimeOffset Now,
    Guid EmployeeId,
    string EmployeeName);
