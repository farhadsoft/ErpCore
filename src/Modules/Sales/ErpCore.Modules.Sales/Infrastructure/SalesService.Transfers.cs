using System.Diagnostics;
using System.Globalization;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// Sending the goods of a customer order to its shop (plan 60, H1). Sales decides what may be sent and keeps which documents it was
/// sent with; Inventory posts the transfer on this service's transaction and answers where its goods are.
/// </summary>
internal sealed partial class SalesService
{
    private static readonly Error MarkedForTransfer = new(
        "sales.order_marked",
        "The order is marked for deletion; unmark it first.");

    private static readonly Error NoShop = new(
        "sales.order_no_warehouse",
        "The order names no warehouse, so there is nowhere to send its goods.");

    private static readonly Error NothingToSend = new(
        "sales.order_nothing_left",
        "Nothing of this order is left to send.");

    public async Task<Result<OrderSentView>> TransferOrderAsync(
        Guid id,
        OrderTransferInput input,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<OrderSentView>(TenantRequired);
        }

        // Asked first: the goods leave a location of the member's own. They go to the order's shop, taken from the order, which need
        // not be one of theirs.
        var scope = await dataScope.GetAsync(cancellationToken);
        if (!scope.Allows(input.FromWarehouseId))
        {
            return Result.Failure<OrderSentView>(SalesScope.OutOfScope);
        }

        if (input.Lines.Count == 0)
        {
            return SendRefused("sales.lines_invalid", "A transfer has at least one line.", "/lines");
        }

        if (input.Lines.Index().FirstOrDefault(line => line.Item.Quantity <= 0m) is { Item: not null } empty)
        {
            return SendRefused("sales.lines_invalid", "A quantity above 0.", $"/lines/{empty.Index}/quantity");
        }

        // Before the transaction: an own employee record is saved on Identity's connection.
        var employee = await EmployeeStamp.ResolveAsync(employees, null, cancellationToken);
        if (employee.IsFailure)
        {
            return Result.Failure<OrderSentView>(employee.Error!);
        }

        // The company row and then the order, as every command that writes a dated document takes them. Held to the commit, so a
        // second send of the order waits here and then counts what this one sent.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            _ = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
            var order = await LockedOrderAsync(id, cancellationToken);
            if (order is null)
            {
                return Result.Failure<OrderSentView>(OrderNotFound(id));
            }

            if (order.DeletionMarked)
            {
                return Result.Failure<OrderSentView>(MarkedForTransfer);
            }

            if (order.WarehouseId is not { } shop)
            {
                return Result.Failure<OrderSentView>(NoShop);
            }

            if (await CapRefusalAsync(order.Id, input.Lines, cancellationToken) is { } refused)
            {
                return Result.Failure<OrderSentView>(refused);
            }

            var posted = await transferPosting.PostAsync(
                new SourcedTransfer(
                    input.FromWarehouseId,
                    shop,
                    [
                        .. input.Lines.Select(line => new StockPostingLine(
                            line.ProductId, line.Quantity, UnitCost: null, CharacteristicId: line.CharacteristicId)),
                    ],
                    new TransferSource(TransferSourceKinds.SalesOrder, order.Id.Value),
                    employee.Value.Id,
                    employee.Value.Name),
                transaction.GetDbTransaction(),
                cancellationToken);
            if (posted.IsFailure)
            {
                return Result.Failure<OrderSentView>(posted.Error!);
            }

            db.OrderTransfers.Add(OrderTransfer.Create(tenantId, order.Id, posted.Value.DocumentId));
            foreach (var movement in posted.Value.Events)
            {
                await outbox.PublishAsync(movement);
            }

            var view = new OrderSentView(posted.Value.DocumentId, posted.Value.Number);
            await idempotency.RecordAsync(db, view);
            await audit.WriteAsync([Sent(order, input, view)], db, cancellationToken);

            // The flush saves the link, the key and the envelopes and commits this transaction, the movements and the document with it.
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
            return Result.Success(view);
        }
        catch
        {
            // A fault rolls the transaction back, so nothing this attempt tracked may stay for the next save on the scope.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<IReadOnlyList<TransferableOrderView>> ListTransferableOrdersAsync(
        int limit,
        Guid? cursor,
        CancellationToken cancellationToken)
    {
        var take = Math.Clamp(limit, 1, OrderFilter.PageMax);

        // Every shop's orders, a limited member's too: their warehouse may serve any shop, and no money or customer is read. An
        // invoiced order with no draft invoice is sold on posted invoices, so nothing of it is left; the others are counted below.
        var candidates = db.Orders.AsNoTracking()
            .Where(order => !order.DeletionMarked
                && order.WarehouseId != null
                && (order.Status == SalesOrderStatus.Draft
                    || db.Invoices.Any(invoice => invoice.OrderId == order.Id
                        && invoice.Status == InvoiceStatus.Draft
                        && !invoice.DeletionMarked)));

        // What is left is counted here, not asked of the database, so orders are read until the page is full.
        var found = new List<TransferableOrderView>();
        var before = cursor;
        while (found.Count < take)
        {
            var query = before is { } last ? candidates.Where(order => order.Id < new SalesOrderId(last)) : candidates;
            var batch = await query.OrderByDescending(order => order.Id).Take(OrderFilter.PageMax).ToListAsync(cancellationToken);
            found.AddRange(await TransferableAsync(batch, cancellationToken));
            if (batch.Count < OrderFilter.PageMax)
            {
                break;
            }

            before = batch[^1].Id.Value;
        }

        return [.. found.Take(take)];
    }

    /// <summary>Those of these orders that have goods left to send, in the order given.</summary>
    private async Task<IReadOnlyList<TransferableOrderView>> TransferableAsync(
        List<SalesOrder> orders,
        CancellationToken cancellationToken)
    {
        if (orders.Count == 0)
        {
            return [];
        }

        SalesOrderId[] ids = [.. orders.Select(order => order.Id)];
        var orderIds = ids.Select(id => (SalesOrderId?)id).ToArray();
        var lines = await LinesOfAsync([.. ids], cancellationToken);
        var invoices = await db.Invoices.AsNoTracking()
            .Where(invoice => orderIds.Contains(invoice.OrderId)
                && invoice.Kind == InvoiceKind.Invoice
                && invoice.Status == InvoiceStatus.Posted)
            .ToListAsync(cancellationToken);
        var invoiceLines = await InvoiceLinesOfAsync([.. invoices.Select(invoice => invoice.Id)], cancellationToken);
        var soldFrom = invoices.ToLookup(invoice => invoice.OrderId!.Value);
        var links = await db.OrderTransfers.AsNoTracking()
            .Where(transfer => ids.Contains(transfer.OrderId))
            .ToListAsync(cancellationToken);
        var progress = (await transferProgress.OfAsync([.. links.Select(link => link.DocumentId)], cancellationToken))
            .ToLookup(row => row.DocumentId);
        var sentFor = links.ToLookup(link => link.OrderId, link => link.DocumentId);

        var rows = orders.ToDictionary(
            order => order.Id,
            order => TransferCap.Of(
                [.. lines.GetValueOrDefault(order.Id.Value, []).Select(line => new OrderedPiece(
                    line.Id.Value, line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent, line.CharacteristicId))],
                Sold(soldFrom[order.Id], invoiceLines),
                [.. sentFor[order.Id]
                    .SelectMany(document => progress[document])
                    .Select(row => new SentPiece(row.ProductId, row.CharacteristicId, row.TakenIn, row.OnTheWay))]));

        // A service is never sent, so it neither shows nor keeps an order on the list.
        var kinds = await products.GetKindsAsync(
            [.. rows.Values.SelectMany(order => order).Select(row => row.ProductId).Distinct()], cancellationToken);
        var open = orders
            .Select(order => (Order: order, Goods: rows[order.Id].Where(row => kinds.GetValueOrDefault(row.ProductId) == ProductKinds.Goods).ToList()))
            .Where(order => order.Goods.Any(row => row.Left > 0m))
            .ToList();
        var names = await products.GetNamesAsync(
            [.. open.SelectMany(order => order.Goods).Select(row => row.ProductId).Distinct()], cancellationToken);
        var values = await ValuesAsync(open.SelectMany(order => order.Goods).Select(row => row.CharacteristicId), cancellationToken);

        return
        [
            .. open.Select(order => new TransferableOrderView(
                order.Order.Id.Value,
                order.Order.Number,
                order.Order.WarehouseId!.Value,
                order.Order.OrderDate,
                [.. order.Goods.Select(row => new TransferableLineView(
                    row.ProductId,
                    names[row.ProductId],
                    row.CharacteristicId,
                    row.CharacteristicId is { } value ? values.GetValueOrDefault(value)?.Value : null,
                    row.Quantity,
                    row.Moved,
                    row.InTransit,
                    row.Left))])),
        ];
    }

    /// <summary>Why these lines cannot be sent for the order, or null. The caller holds the order lock.</summary>
    private async Task<Error?> CapRefusalAsync(
        SalesOrderId orderId,
        IReadOnlyList<SendLineInput> wanted,
        CancellationToken cancellationToken)
    {
        var sales = await SalesOfAsync(orderId, cancellationToken);
        var sent = await SentAsync(orderId, cancellationToken);
        OrderedPiece[] lines =
        [
            .. sales.Lines.Select(line => new OrderedPiece(
                line.Id.Value, line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent, line.CharacteristicId)),
        ];
        List<IReadOnlyList<SoldPiece>> posted =
        [
            .. Sold(sales.Invoices.Where(invoice => invoice.Status == InvoiceStatus.Posted), sales.InvoiceLines),
        ];

        if (TransferCap.Of(lines, posted, sent).All(row => row.Left == 0m))
        {
            return NothingToSend;
        }

        var named = lines.ToLookup(line => line.ProductId, line => line.CharacteristicId);
        foreach (var (index, line) in wanted.Index())
        {
            if (!named.Contains(line.ProductId))
            {
                return LineRefusal(
                    "sales.lines_invalid", $"Line {index + 1}: not a product of this order.", $"/lines/{index}/productId");
            }

            // A line of the order that names no value is served by any.
            if (line.CharacteristicId is not null
                && !named[line.ProductId].Contains(line.CharacteristicId)
                && !named[line.ProductId].Contains(null))
            {
                return LineRefusal(
                    "sales.lines_invalid", $"Line {index + 1}: not a value this order names.", $"/lines/{index}/characteristicId");
            }
        }

        // A line that names no value of a product ordered only by value (the company switched them off since) counts against the
        // product as a whole. With them on, the posting refuses it.
        var asOne = wanted
            .Where(line => line.CharacteristicId is null && !named[line.ProductId].Contains(null))
            .Select(line => line.ProductId)
            .ToHashSet();
        var rows = TransferCap.Of(lines, posted, sent, asOne);
        var asked = wanted.Index()
            .GroupBy(line => rows.FirstOrDefault(row =>
                    row.ProductId == line.Item.ProductId && row.CharacteristicId == line.Item.CharacteristicId)
                ?? rows.First(row => row.ProductId == line.Item.ProductId && row.CharacteristicId is null));
        foreach (var row in asked)
        {
            // Each line on its own first: adding up two near the largest number would overflow.
            if (row.Any(line => line.Item.Quantity > row.Key.Left) || row.Sum(line => line.Item.Quantity) > row.Key.Left)
            {
                var index = row.First().Index;
                return LineRefusal(
                    "sales.order_quantity_exceeded",
                    string.Create(CultureInfo.InvariantCulture, $"Line {index + 1}: only {row.Key.Left:0.####} is left to send."),
                    $"/lines/{index}/quantity");
            }
        }

        return null;
    }

    private IQueryable<OrderTransfer> TransfersOf(SalesOrderId orderId) =>
        db.OrderTransfers.AsNoTracking().Where(transfer => transfer.OrderId == orderId);

    /// <summary>What the order's transfers have done, as Inventory has it now.</summary>
    private async Task<IReadOnlyList<SentPiece>> SentAsync(SalesOrderId orderId, CancellationToken cancellationToken)
    {
        var documents = await TransfersOf(orderId).Select(transfer => transfer.DocumentId).ToListAsync(cancellationToken);
        return
        [
            .. (await transferProgress.OfAsync(documents, cancellationToken))
                .Select(row => new SentPiece(row.ProductId, row.CharacteristicId, row.TakenIn, row.OnTheWay)),
        ];
    }

    /// <summary>The transfers of each of these orders, the oldest first.</summary>
    private async Task<ILookup<Guid, OrderTransferView>> OrderTransfersAsync(
        IReadOnlyList<SalesOrderId> orderIds,
        CancellationToken cancellationToken)
    {
        var links = await db.OrderTransfers.AsNoTracking()
            .Where(transfer => orderIds.Contains(transfer.OrderId))
            .OrderBy(transfer => transfer.Id)
            .ToListAsync(cancellationToken);
        var documents = (await transferProgress.OfAsync([.. links.Select(link => link.DocumentId)], cancellationToken))
            .ToLookup(row => row.DocumentId);
        return links.ToLookup(
            link => link.OrderId.Value,
            link =>
            {
                var goods = documents[link.DocumentId];
                var first = goods.First();
                return new OrderTransferView(link.DocumentId, first.Number, first.DocumentDate, goods.Any(row => row.OnTheWay > 0m));
            });
    }

    private AuditRecord Sent(SalesOrder order, OrderTransferInput input, OrderSentView sent) =>
        new(
            nameof(SalesOrder),
            order.Id.Value.ToString(),
            "order.transfer",
            [
                new AuditFieldChange("transfer", null, sent.DocumentId.ToString()),
                new AuditFieldChange("from", null, input.FromWarehouseId.ToString()),
                new AuditFieldChange("lines", null, input.Lines.Count.ToString(CultureInfo.InvariantCulture)),
            ],
            tenant.UserId,
            tenant.Current?.Value,
            clock.UtcNow,
            Activity.Current?.TraceId.ToString());

    private static Error LineRefusal(string code, string message, string field) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    private static Result<OrderSentView> SendRefused(string code, string message, string field) =>
        Result.Failure<OrderSentView>(LineRefusal(code, message, field));
}
