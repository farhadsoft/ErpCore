using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>One debt to a supplier, whatever is paid of it.</summary>
internal sealed record SupplierDebt(
    string Kind, Guid Id, string? Number, DateOnly Date, Guid? WarehouseId, string? WarehouseName, decimal Amount);

/// <summary>A payment to a supplier, or its undo with the amount negative.</summary>
internal sealed record SupplierMoney(DateOnly Date, decimal Amount);

/// <summary>
/// What one supplier was owed and was paid. Payments name no receipt: they close <see cref="Debts"/> in their order, the opening debt
/// first however late it was typed, then the receipts as they were posted. The one place that says what is owed and what is paid.
/// </summary>
internal sealed record SupplierAccount(Guid? SupplierId, string? Name, IReadOnlyList<SupplierDebt> Debts, IReadOnlyList<SupplierMoney> Money)
{
    public decimal Paid => Money.Sum(row => row.Amount);

    public decimal Owed => Debts.Sum(debt => debt.Amount) - Paid;

    /// <summary>What was owed at the end of a day: the debts and the payments dated up to it.</summary>
    public decimal OwedOn(DateOnly date) =>
        Debts.Where(debt => debt.Date <= date).Sum(debt => debt.Amount) - Money.Where(row => row.Date <= date).Sum(row => row.Amount);

    /// <summary>
    /// The day from <paramref name="date"/> on when the least was owed, and how much: that day itself, or a later one something was paid on.
    /// A payment dated back lowers the debt of every day after it, so it takes no more than this.
    /// </summary>
    public (DateOnly Day, decimal Owed) LeastOwedFrom(DateOnly date) =>
        Money.Select(row => row.Date).Where(day => day > date).Prepend(date).Distinct().Order()
            .Select(day => (Day: day, Owed: OwedOn(day)))
            .MinBy(least => least.Owed);

    /// <summary>The part of each debt the payments have closed, in the order of <see cref="Debts"/>.</summary>
    public IEnumerable<(SupplierDebt Debt, decimal Paid)> Parts()
    {
        var older = 0m;
        foreach (var debt in Debts)
        {
            yield return (debt, Math.Clamp(Paid - older, 0m, debt.Amount));
            older += debt.Amount;
        }
    }
}

/// <summary>Reads the accounts of suppliers. Whoever decides from one holds the supplier's <see cref="SupplierDebtLock"/> first.</summary>
internal sealed class SupplierDebtReader(PaymentsDbContext db, ISupplierReceiptQuery receipts) : ISupplierDebtQuery
{
    public async Task<decimal?> PaidPartOfReceiptAsync(Guid supplierId, Guid receiptDocumentId, CancellationToken cancellationToken) =>
        (await ReadAsync(supplierId, cancellationToken)).Parts()
            .Where(part => part.Debt.Kind == OpenDebtKinds.Receipt && part.Debt.Id == receiptDocumentId)
            .Select(part => (decimal?)part.Paid)
            .FirstOrDefault();

    public async Task<IReadOnlyList<SupplierPaymentName>> PaymentsToReverseAsync(
        Guid supplierId, Guid receiptDocumentId, CancellationToken cancellationToken)
    {
        var account = await ReadAsync(supplierId, cancellationToken);
        var older = account.Debts.TakeWhile(debt => debt.Kind != OpenDebtKinds.Receipt || debt.Id != receiptDocumentId).ToList();
        if (older.Count == account.Debts.Count)
        {
            return [];
        }

        // The debts before the receipt are closed first, so it is unpaid once no more than they come to is left paid.
        var above = account.Paid - older.Sum(debt => debt.Amount);
        if (above <= 0m)
        {
            return [];
        }

        var standing = await db.MoneyOut.AsNoTracking()
            .Where(row => row.Kind == MoneyOutKinds.Supplier && row.SupplierId == supplierId && row.ReversesId == null
                && !db.MoneyOut.Any(undo => undo.ReversesId == row.Id))
            .OrderByDescending(row => row.Date)
            .ThenByDescending(row => row.CreatedAt)
            .ThenByDescending(row => row.Id)
            .Select(row => new { row.Id, row.Number, row.Date, row.Amount })
            .ToListAsync(cancellationToken);
        var named = new List<SupplierPaymentName>();
        foreach (var payment in standing)
        {
            if (above <= 0m)
            {
                break;
            }

            named.Add(new SupplierPaymentName(payment.Id.Value, payment.Number, payment.Date));
            above -= payment.Amount;
        }

        return named;
    }

    public async Task<SupplierAccount> ReadAsync(Guid supplierId, CancellationToken cancellationToken) =>
        (await ReadAllAsync(supplierId, cancellationToken)).SingleOrDefault() ?? new SupplierAccount(supplierId, null, [], []);

    /// <summary>Every supplier with a debt or a payment, or the one asked for. Goods received from nobody named are an account without an id.</summary>
    public async Task<IReadOnlyList<SupplierAccount>> ReadAllAsync(Guid? supplierId, CancellationToken cancellationToken)
    {
        var received = (await receipts.ListAsync(supplierId, cancellationToken)).ToLookup(receipt => receipt.SupplierId);
        var openings = (await db.StandingSupplierDebts()
                .Where(debt => supplierId == null || debt.SupplierId == supplierId)
                .ToListAsync(cancellationToken))
            .ToLookup(debt => (Guid?)debt.SupplierId);
        var money = (await db.MoneyOut.AsNoTracking()
                .Where(row => row.Kind == MoneyOutKinds.Supplier && (supplierId == null || row.SupplierId == supplierId))
                .Select(row => new { row.SupplierId, row.Date, row.Amount })
                .ToListAsync(cancellationToken))
            .ToLookup(row => row.SupplierId, row => new SupplierMoney(row.Date, row.Amount));

        return
        [
            .. received.Select(group => group.Key)
                .Concat(openings.Select(group => group.Key))
                .Concat(money.Select(group => group.Key))
                .Distinct()
                .Select(id => new SupplierAccount(
                    id,
                    received[id].LastOrDefault()?.SupplierName,
                    [
                        .. openings[id].Select(debt => new SupplierDebt(
                            OpenDebtKinds.Opening, debt.Id.Value, null, debt.EntryDate, null, null, debt.Amount)),
                        .. received[id].Select(receipt => new SupplierDebt(
                            OpenDebtKinds.Receipt,
                            receipt.DocumentId,
                            receipt.Number,
                            receipt.Date,
                            receipt.WarehouseId,
                            receipt.WarehouseName,
                            receipt.Total)),
                    ],
                    [.. money[id]])),
        ];
    }

    /// <summary>
    /// What the payments have closed of each of these opening debts, by its id. A supplier's opening debt is the first a payment closes,
    /// so no receipt is read for it.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, decimal>> PaidOfOpeningsAsync(
        IReadOnlyList<SupplierOpeningDebt> openings, CancellationToken cancellationToken)
    {
        Guid?[] suppliers = [.. openings.Select(debt => (Guid?)debt.SupplierId)];
        var paid = (await db.MoneyOut.AsNoTracking()
                .Where(row => row.Kind == MoneyOutKinds.Supplier && suppliers.Contains(row.SupplierId))
                .GroupBy(row => row.SupplierId)
                .Select(group => new { group.Key, Amount = group.Sum(row => row.Amount) })
                .ToListAsync(cancellationToken))
            .ToDictionary(row => row.Key!.Value, row => row.Amount);
        return openings.ToDictionary(debt => debt.Id.Value, debt => Math.Clamp(paid.GetValueOrDefault(debt.SupplierId), 0m, debt.Amount));
    }

    /// <summary>Waits for everybody else who decides from this supplier's account. Inside a transaction, after the closing date lock.</summary>
    public Task LockAsync(SharedKernel.TenantId tenantId, Guid supplierId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({SupplierDebtLock.Key(tenantId, supplierId)}))",
            cancellationToken);
}
