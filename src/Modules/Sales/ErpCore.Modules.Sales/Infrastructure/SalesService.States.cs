using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>What an order read says is paid, moved and sold (plan 60, H5): counted from the documents, batched for a page.</summary>
internal sealed partial class SalesService
{
    /// <summary>The orders with their states. <paramref name="withGoods"/> adds the goods to send, for the read of one order.</summary>
    private async Task<IReadOnlyList<OrderView>> WithStatesAsync(
        IReadOnlyList<OrderView> views,
        bool withGoods,
        CancellationToken cancellationToken)
    {
        if (views.Count == 0 || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return views;
        }

        SalesOrderId[] ids = [.. views.Select(view => new SalesOrderId(view.Id))];
        var orderIds = ids.Select(id => (SalesOrderId?)id).ToArray();

        // Only what is posted is sold, and every shop's counts.
        var invoices = await db.Invoices.AsNoTracking()
            .Where(invoice => orderIds.Contains(invoice.OrderId)
                && invoice.Kind == InvoiceKind.Invoice
                && invoice.Status == InvoiceStatus.Posted)
            .ToListAsync(cancellationToken);
        InvoiceId[] invoiceIds = [.. invoices.Select(invoice => invoice.Id)];
        var invoiceLines = await InvoiceLinesOfAsync(invoiceIds, cancellationToken);
        var credited = await CreditedByLineAsync(invoiceIds, cancellationToken);
        var money = await orderMoney.AmountsAsync(
            [.. views.Select(view => view.Id)], [.. invoiceIds.Select(id => id.Value)], cancellationToken);

        var links = await db.OrderTransfers.AsNoTracking()
            .Where(transfer => ids.Contains(transfer.OrderId))
            .ToListAsync(cancellationToken);
        var progress = (await transferProgress.OfAsync([.. links.Select(link => link.DocumentId)], cancellationToken))
            .ToLookup(row => row.DocumentId);
        var sentFor = links.ToLookup(link => link.OrderId.Value, link => link.DocumentId);
        var found = await products.GetManyAsync(
            [.. views.SelectMany(view => view.Lines).Select(line => line.ProductId).Distinct()], cancellationToken);
        var soldFrom = invoices.ToLookup(invoice => invoice.OrderId!.Value.Value);
        var currency = profile.BaseCurrency;

        var policies = new Dictionary<DateOnly, VatPolicy?>();
        var payer = new Dictionary<DateOnly, bool>();
        var result = new List<OrderView>(views.Count);
        foreach (var view in views)
        {
            OrderedPiece[] pieces =
            [
                .. view.Lines.Select(line => new OrderedPiece(
                    line.Id, line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent, line.CharacteristicId)),
            ];
            var posted = soldFrom[view.Id].OrderBy(invoice => invoice.PostedAt).ThenBy(invoice => invoice.Id).ToList();
            List<IReadOnlyList<SoldPiece>> sold = [.. Sold(posted, invoiceLines)];
            var open = OrderMatching.Open(pieces, sold);
            var soldState = OrderStates.Sold(pieces, open);
            var goods = TransferCap
                .Of(
                    pieces,
                    sold,
                    [.. sentFor[view.Id]
                        .SelectMany(document => progress[document])
                        .Select(row => new SentPiece(row.ProductId, row.CharacteristicId, row.TakenIn, row.OnTheWay))])
                .Where(row => found.GetValueOrDefault(row.ProductId)?.Kind == ProductKinds.Goods)
                .ToList();

            result.Add(view with
            {
                Sold = soldState,
                Moved = OrderStates.Moved(goods, soldState == OrderStates.Full, sentFor[view.Id].Any()),
                Paid = await PaidOfAsync(view, pieces, posted, sold, soldState == OrderStates.Full),
                ToSend = withGoods ? await ToSendAsync(goods, found, cancellationToken) : null,
            });
        }

        return result;

        LineCredit CreditOf(InvoiceLine line) => credited.GetValueOrDefault(line.Id) ?? new LineCredit(0m, 0m, 0m);

        async Task<VatPolicy?> PolicyOnAsync(DateOnly date) =>
            policies.TryGetValue(date, out var known) ? known : policies[date] = await vatPolicies.GetAsync(date, cancellationToken);

        // Null where the order cannot be valued, which a company with a VAT policy on its dates never meets.
        async Task<OrderPaidView?> PaidOfAsync(
            OrderView view,
            OrderedPiece[] pieces,
            List<Invoice> posted,
            List<IReadOnlyList<SoldPiece>> sold,
            bool soldInFull)
        {
            // An order stores no amounts and no VAT status: it comes to what its lines do on its own date.
            if (await PolicyOnAsync(view.OrderDate) is not { } ordered)
            {
                return null;
            }

            if (!payer.TryGetValue(view.OrderDate, out var isPayer))
            {
                payer[view.OrderDate] = isPayer = await vatStatuses.IsPayerOnAsync(view.OrderDate, cancellationToken);
            }

            var total = VatCalculator.Calculate(
                [.. view.Lines.Select(line => new LineInput(
                    line.Quantity, line.UnitPrice, line.DiscountPercent, found[line.ProductId].VatRateCode))],
                ordered,
                currency,
                isPayer);
            if (total.IsFailure)
            {
                return null;
            }

            var paidInvoices = new List<PaidInvoice>(posted.Count);
            var owed = false;
            foreach (var (index, invoice) in posted.Index())
            {
                var lines = LinesOf(invoiceLines, invoice.Id).OrderBy(line => line.LineNo).ToList();
                var paid = money.PaidOnInvoice.GetValueOrDefault(invoice.Id.Value);
                owed |= invoice.GrossAmount - lines.Sum(line => CreditOf(line).Returned + CreditOf(line).Lowered) - paid > 0m;
                if (await PolicyOnAsync(invoice.IssueDate) is not { } policy)
                {
                    return null;
                }

                var parts = OrderPart.ByLine(
                    pieces, sold.Take(index), [.. lines.Select(line => Billed(line, line.GrossAmount))], policy, currency);
                if (parts.IsFailure)
                {
                    return null;
                }

                var orderPart = parts.Value.Sum(part =>
                    OrderPart.AfterCredits(part.Value, lines[part.Key].GrossAmount, CreditOf(lines[part.Key]), policy));
                paidInvoices.Add(new PaidInvoice(paid, Math.Min(orderPart, invoice.GrossAmount)));
            }

            var amount = OrderStates.PaidAmount(money.Held.GetValueOrDefault(view.Id), paidInvoices);
            return new OrderPaidView(
                OrderStates.Paid(amount, total.Value.Gross, soldInFull && !owed), amount, total.Value.Gross);
        }
    }

    /// <summary>What the posted credit notes of these invoices took off each of their lines.</summary>
    private async Task<Dictionary<InvoiceLineId, LineCredit>> CreditedByLineAsync(
        InvoiceId[] invoiceIds,
        CancellationToken cancellationToken)
    {
        if (invoiceIds.Length == 0)
        {
            return [];
        }

        var corrected = invoiceIds.Select(id => (InvoiceId?)id).ToArray();
        var notes = await db.Invoices.AsNoTracking()
            .Where(note => corrected.Contains(note.CorrectsInvoiceId)
                && note.Kind == InvoiceKind.CreditNote
                && note.Status == InvoiceStatus.Posted)
            .Select(note => note.Id)
            .ToListAsync(cancellationToken);
        var lines = await InvoiceLinesOfAsync(notes, cancellationToken);
        return lines.Values
            .SelectMany(note => note)
            .Where(line => line.CorrectsLineId is not null)
            .GroupBy(line => line.CorrectsLineId!.Value)
            .ToDictionary(
                group => group.Key,
                group => new LineCredit(
                    group.Where(line => line.NewUnitPrice is null).Sum(line => line.GrossAmount),
                    group.Where(line => line.NewUnitPrice is null).Sum(line => line.Quantity),
                    group.Where(line => line.NewUnitPrice is not null).Sum(line => line.GrossAmount)));
    }

    private async Task<IReadOnlyList<TransferableLineView>> ToSendAsync(
        List<ToSend> goods,
        IReadOnlyDictionary<Guid, ProductInfo> found,
        CancellationToken cancellationToken)
    {
        var values = await ValuesAsync(goods.Select(row => row.CharacteristicId), cancellationToken);
        return
        [
            .. goods.Select(row => new TransferableLineView(
                row.ProductId,
                found[row.ProductId].Name,
                row.CharacteristicId,
                row.CharacteristicId is { } value ? values.GetValueOrDefault(value)?.Value : null,
                row.Quantity,
                row.Moved,
                row.InTransit,
                row.Left)),
        ];
    }
}
