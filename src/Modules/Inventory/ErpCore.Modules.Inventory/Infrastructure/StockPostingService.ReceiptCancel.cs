using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

internal sealed partial class StockPostingService
{
    /// <summary>How many payments a refused cancel names; the rest are counted.</summary>
    private const int PaymentsNamed = 20;

    /// <summary>
    /// Takes back the stock of a goods receipt (ERPCO-713), on the transaction in which <see cref="StockDocumentService"/> holds the
    /// company row and the lock of the receipt's header. The lock order is the plan's, as amended by the Auditor's note N4: company row
    /// (taken by the caller), header (the caller), the balances in <see cref="LockAsync"/> order, then the supplier's debt lock; only then
    /// are the refusals R7, R3, R2, R4, R5 and R6 decided, on copies of the locked balances, and the first refusal writes nothing.
    /// One <c>receipt_cancel</c> movement is written per product and characteristic of the receipt, dated today in the company's time
    /// zone, with the quantity negated and the value <c>v</c> that <see cref="StockCosting.CancelReceipt"/> takes out of the product's
    /// balance (shared over its movements by their cost); its event carries the receipt's own cost of the movement (<c>ReceiptCost</c>),
    /// so the ledger books Dr GRNI c, Cr inventory v and the difference to cost of goods sold. The movements carry no source key.
    /// Nothing is saved here.
    /// </summary>
    internal async Task<Result<StockPostingResult>> ReverseReceiptAsync(
        StockDocument document,
        LockedClosingDate closing,
        ISupplierDebtQuery debts,
        ILedgerBalanceQuery ledger,
        CancellationToken cancellationToken)
    {
        var company = await CompanyAsync(cancellationToken);
        if (company.IsFailure)
        {
            return Result.Failure<StockPostingResult>(company.Error!);
        }

        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A receipt is cancelled inside the caller's transaction.");
        }

        var (tenantId, currency, timeZone) = company.Value;

        // The cancel is dated today and never back, so no past month changes (R7).
        var now = clock.UtcNow;
        var today = CompanyTime.Today(now, timeZone);
        if (ClosedPeriod.Refusal(today, closing) is { } closed)
        {
            return Result.Failure<StockPostingResult>(new Error(
                "inventory.cancel_period_closed",
                $"Not cancelled: the books are closed up to {closed.Extensions!["closedUntil"]}.",
                null,
                closed.Extensions));
        }

        var originals = await db.Movements.AsNoTracking()
            .Where(movement => movement.DocumentId == document.Id.Value)
            .OrderBy(movement => movement.LineNo)
            .ToListAsync(cancellationToken);
        var warehouse = document.WarehouseId;
        var asked = originals.Select(movement => movement.ProductId).Distinct().Order().ToList();

        await CharacteristicPostingLock.HoldForPostingAsync(db, tenantId, cancellationToken);
        var balances = await LockAsync([.. asked.Select(product => (warehouse.Value, product))], tenantId, cancellationToken);

        // After the balances, as every path that decides from what a supplier is owed: the debt cannot change under this read.
        if (document.SupplierId is { } supplier)
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtext({SupplierDebtLock.Key(tenantId, supplier)}))",
                cancellationToken);
        }

        // R3: a count of this warehouse posted at or after the receipt, with a line for one of its products, a count that agreed too.
        var posted = document.PostedAt!.Value;
        var counted = await (
                from line in db.CountLines.AsNoTracking()
                join count in db.Counts.AsNoTracking() on line.StockCountId equals count.Id
                where count.WarehouseId == warehouse && count.PostedAt >= posted && asked.Contains(line.ProductId)
                select new { line.ProductId, count.Number, count.DocumentDate })
            .Distinct()
            .ToListAsync(cancellationToken);
        if (counted.Count > 0)
        {
            // Each product with the counts that hold it, and all the counts in the message (decision 174).
            var numbers = string.Join(", ", counted
                .Select(count => new { count.Number, count.DocumentDate })
                .Distinct()
                .OrderBy(count => count.Number, StringComparer.Ordinal)
                .Select(count => $"{count.Number} of {count.DocumentDate:yyyy-MM-dd}"));
            return Result.Failure<StockPostingResult>(await ProductsRefusalAsync(
                "inventory.cancel_counted_after",
                $"Not cancelled: stock was counted after this receipt ({numbers})",
                [.. counted.Select(count => count.ProductId).Distinct()],
                counted.GroupBy(count => count.ProductId).ToDictionary(
                    product => product.Key,
                    product => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                    {
                        ["counts"] = product.OrderBy(count => count.Number, StringComparer.Ordinal)
                            .Select(count => new { number = count.Number, date = $"{count.DocumentDate:yyyy-MM-dd}" })
                            .ToList(),
                    }),
                cancellationToken));
        }

        // R2: the receipt's quantity of a product, or of one of its characteristics, is more than is on hand.
        var rules = await RulesAsync(tenantId, cancellationToken);
        var parts = await PartsAsync([.. asked.Select(product => (warehouse.Value, product))], tenantId, rules, cancellationToken);
        var lacking = new Dictionary<Guid, (decimal Received, decimal Available)>();
        foreach (var product in originals.GroupBy(movement => movement.ProductId))
        {
            var balance = balances[(warehouse.Value, product.Key)];
            var received = product.Sum(movement => movement.Quantity);
            var available = balance.Quantity;
            var isShort = available < received;
            if (parts.IsSplit(balance))
            {
                foreach (var part in product.GroupBy(movement => movement.CharacteristicId))
                {
                    var partAvailable = parts.Available(balance, part.Key, state: null);
                    if (partAvailable < part.Sum(movement => movement.Quantity))
                    {
                        available = Math.Min(available, partAvailable);
                        isShort = true;
                    }
                }
            }

            if (isShort)
            {
                lacking[product.Key] = (received, available);
            }
        }

        if (lacking.Count > 0)
        {
            return Result.Failure<StockPostingResult>(await ProductsRefusalAsync(
                "inventory.cancel_not_enough_stock",
                "Not cancelled: there is not enough of these products in stock",
                [.. lacking.Keys],
                lacking.ToDictionary(
                    pair => pair.Key,
                    pair => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                    {
                        ["received"] = Quantity(pair.Value.Received),
                        ["available"] = Quantity(pair.Value.Available),
                    }),
                cancellationToken));
        }

        // R4: an entry of the receipt that was reversed by hand.
        var costed = originals.Where(movement => movement.TotalCost != 0m).Select(movement => movement.Id.Value).ToList();
        if (costed.Count > 0
            && (await ledger.ReversedSourceIdsAsync(LedgerSourceTypes.InventoryMovement, costed, cancellationToken)).Count > 0)
        {
            return Result.Failure<StockPostingResult>(new Error(
                "inventory.cancel_entry_reversed",
                "Not cancelled: the journal entry of this receipt is already reversed. Ask your accountant."));
        }

        // R5: a payment, or part of one, is applied to this debt. The supplier lock above is held; no answer means the debt is not in the
        // supplier's list, and nothing is cancelled on a guess.
        if (document.SupplierId is { } payer)
        {
            var paid = await debts.PaidPartOfReceiptAsync(payer, document.Id.Value, cancellationToken);
            if (paid is null)
            {
                return Result.Failure<StockPostingResult>(new Error(
                    "inventory.cancel_debt_unknown",
                    "Not cancelled: the supplier's debt for this receipt could not be found."));
            }

            if (paid > 0m)
            {
                return Result.Failure<StockPostingResult>(await PaidRefusalAsync(debts, payer, document.Id.Value, cancellationToken));
            }
        }

        // R6 and the values: once per product, on its sums, over the balance as it is.
        var taken = new Dictionary<Guid, (StockBalanceState After, decimal Value, decimal Cost)>();
        var noValue = new HashSet<Guid>();
        foreach (var product in originals.GroupBy(movement => movement.ProductId))
        {
            var balance = balances[(warehouse.Value, product.Key)];
            var cost = product.Sum(movement => movement.TotalCost);
            var (after, value, _) = StockCosting.CancelReceipt(balance.State, product.Sum(movement => movement.Quantity), cost);
            if (balance.TotalCost < 0m || (value == 0m && cost > 0m))
            {
                noValue.Add(product.Key);
            }

            taken[product.Key] = (after, value, cost);
        }

        if (noValue.Count > 0)
        {
            return Result.Failure<StockPostingResult>(await ProductsRefusalAsync(
                "inventory.cancel_no_value",
                "Not cancelled: the stock on hand has no value, so the receipt's cost cannot be taken out",
                noValue,
                extra: null,
                cancellationToken));
        }

        // The last unit cost of each product after the cancel: the latest incoming movement of a document that is not cancelled, this one
        // excluded.
        var lastCosts = await LastCostsAfterCancelAsync(document, warehouse, asked, cancellationToken);

        var reversalId = Guid.CreateVersion7();
        var movements = new List<StockMovement>(originals.Count);
        var events = new List<StockMoved>(originals.Count);
        var lineNo = 0;
        foreach (var product in originals.GroupBy(movement => movement.ProductId).OrderBy(group => group.Key))
        {
            var balance = balances[(warehouse.Value, product.Key)];
            var (after, value, cost) = taken[product.Key];
            var groups = product.GroupBy(movement => movement.CharacteristicId).ToList();
            var allocated = 0m;
            var running = 0m;
            var whole = cost > 0m ? cost : product.Sum(movement => movement.Quantity);
            for (var index = 0; index < groups.Count; index++)
            {
                var group = groups[index];
                var quantity = group.Sum(movement => movement.Quantity);
                var groupCost = group.Sum(movement => movement.TotalCost);

                // The value is shared by what each part of the receipt cost (by quantity when it cost nothing). The rounding is cumulative, so
                // no share is ever below zero and the parts add up to exactly what the balance gave up; the last part gets the rest.
                running += cost > 0m ? groupCost : quantity;
                var share = index == groups.Count - 1
                    ? value - allocated
                    : StockCosting.Round(value * running / whole, StockCosting.TotalDecimals) - allocated;
                allocated += share;

                parts.Move(balance, group.Key, state: null, -quantity);
                lineNo++;
                var movement = StockMovement.Create(
                    tenantId,
                    reversalId,
                    lineNo,
                    StockMovementKinds.ReceiptCancel,
                    warehouse,
                    product.Key,
                    -quantity,
                    quantity == 0m ? 0m : StockCosting.Round(share / quantity, StockCosting.UnitDecimals),
                    -share,
                    now,
                    today,
                    sourceKey: null,
                    tenant.UserId,
                    characteristicId: group.Key);
                db.Movements.Add(movement);
                movements.Add(movement);
                events.Add(new StockMoved(
                    movement.Id.Value,
                    tenantId,
                    reversalId,
                    movement.Kind,
                    warehouse.Value,
                    movement.ProductId,
                    movement.Quantity,
                    new Money(movement.TotalCost, currency),
                    movement.OccurredAt,
                    SourceKey: null,
                    tenant.UserId,
                    today,
                    ReversesMovementId: null,
                    ReceiptCost: new Money(groupCost, currency)));
            }

            balance.Apply(after with { LastUnitCost = lastCosts.GetValueOrDefault(product.Key) });
        }

        return Result.Success(new StockPostingResult(reversalId, [.. movements.Select(movement => View(movement, currency))], events));
    }

    /// <summary>
    /// The unit cost of the latest incoming movement of each product in the warehouse, from documents that are not cancelled and not
    /// this receipt; a product with none has 0.
    /// </summary>
    private async Task<Dictionary<Guid, decimal>> LastCostsAfterCancelAsync(
        StockDocument document,
        WarehouseId warehouse,
        List<Guid> asked,
        CancellationToken cancellationToken)
    {
        var cancelled = (await db.Documents.AsNoTracking()
                .Where(other => other.CancelledAt != null || other.Id == document.Id)
                .Select(other => other.Id)
                .ToListAsync(cancellationToken))
            .Select(id => id.Value)
            .ToList();
        var rows = await db.Movements.AsNoTracking()
            .Where(movement => movement.WarehouseId == warehouse
                && asked.Contains(movement.ProductId)
                && movement.Quantity > 0
                && movement.UnitCost >= 0
                && !cancelled.Contains(movement.DocumentId))
            .GroupBy(movement => movement.ProductId)
            .Select(group => group
                .OrderByDescending(movement => movement.OccurredAt)
                .ThenByDescending(movement => movement.LineNo)
                .Select(movement => new { movement.ProductId, movement.UnitCost })
                .First())
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.ProductId, row => row.UnitCost);
    }

    /// <summary>A refusal that names every product at fault, with what the refusal knows of each (R2 adds received and available).</summary>
    private async Task<Error> ProductsRefusalAsync(
        string code,
        string title,
        IReadOnlyCollection<Guid> faulty,
        Dictionary<Guid, IReadOnlyDictionary<string, object?>>? extra,
        CancellationToken cancellationToken)
    {
        var known = await products.GetManyAsync(faulty, cancellationToken);
        var named = new List<Dictionary<string, object?>>();
        var labels = new List<string>();
        foreach (var productId in faulty.Order())
        {
            var product = known.GetValueOrDefault(productId);
            labels.Add(product is null ? "this product" : $"{product.Code} {product.Name}");
            var item = new Dictionary<string, object?>
            {
                ["productId"] = productId,
                ["productCode"] = product?.Code,
                ["productName"] = product?.Name,
                ["unit"] = product?.UnitCode,
            };
            if (extra is not null && extra.TryGetValue(productId, out var more))
            {
                foreach (var (key, value) in more)
                {
                    item[key] = value;
                }
            }

            named.Add(item);
        }

        return new Error(
            code,
            $"{title}: {string.Join(", ", labels)}.",
            null,
            new Dictionary<string, object?> { ["products"] = named });
    }

    /// <summary>
    /// The refusal of a receipt whose debt is paid. It names the payments to reverse (decision 174) to who may open the list of payments to
    /// suppliers, without amounts; anybody else is told only that the debt is paid.
    /// </summary>
    private async Task<Error> PaidRefusalAsync(ISupplierDebtQuery debts, Guid supplierId, Guid receiptId, CancellationToken cancellationToken)
    {
        const string code = "inventory.cancel_paid";
        var payments = await paymentAccess.CanReadAsync(cancellationToken)
            ? await debts.PaymentsToReverseAsync(supplierId, receiptId, cancellationToken)
            : [];
        if (payments.Count == 0)
        {
            return new Error(code, "Not cancelled: this debt is paid, at least in part. Reverse the payment first.");
        }

        var named = payments.Take(PaymentsNamed).ToList();
        var words = string.Join(", ", named.Select(payment => $"{payment.Number} of {payment.Date:yyyy-MM-dd}"));
        var more = payments.Count - named.Count;
        return new Error(
            code,
            $"Not cancelled: this debt is paid, at least in part. Reverse first: {words}{(more > 0 ? $" and {more} more" : string.Empty)}.",
            null,
            new Dictionary<string, object?>
            {
                ["payments"] = named.Select(payment => new { id = payment.Id, number = payment.Number, date = $"{payment.Date:yyyy-MM-dd}" }).ToList(),
                ["paymentCount"] = payments.Count,
            });
    }
}
