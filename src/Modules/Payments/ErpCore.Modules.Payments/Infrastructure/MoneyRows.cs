using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>What moved a till, and whether it put money in or took it out.</summary>
internal static class TillMoves
{
    public const string Opening = "opening";

    public const string Payment = "payment";

    public const string Refund = "refund";

    public const string AdvanceIn = "advance_in";

    public const string AdvanceBack = "advance_back";

    public const string Expense = "expense";

    public const string TransferIn = "transfer_in";

    public const string TransferOut = "transfer_out";

    public const string OwnerIn = "owner_in";

    public const string OwnerOut = "owner_out";

    public const string Supplier = "supplier";

    /// <summary>1 or -1. A row that takes another one back carries its amount negative, so it needs no sign of its own.</summary>
    public static decimal Sign(string kind) => kind switch
    {
        Opening or Payment or AdvanceIn or TransferIn or OwnerIn => 1m,
        Refund or AdvanceBack or Expense or TransferOut or OwnerOut or Supplier => -1m,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a movement of a till."),
    };
}

/// <summary>One dated row of money, in a till or in the bank.</summary>
internal sealed class CashRow
{
    public Guid? WarehouseId { get; init; }

    public string Method { get; init; } = string.Empty;

    public DateOnly Date { get; init; }

    public string Kind { get; init; } = string.Empty;

    public decimal Amount { get; init; }
}

/// <summary>One row of money that needs a start date on or before its own.</summary>
internal sealed class DatedRow
{
    public Guid? WarehouseId { get; init; }

    public DateOnly Date { get; init; }

    public string Method { get; init; } = string.Empty;
}

/// <summary>
/// Every table money moves through, read as one. A new table of money belongs in both lists below, or the tills stop adding up to the cash
/// account. Advance money used on an invoice is not here: nothing moves.
/// </summary>
internal static class MoneyRows
{
    /// <summary>The openings nobody took back.</summary>
    public static IQueryable<MoneyOpening> StandingOpenings(this PaymentsDbContext db) =>
        db.MoneyOpenings.AsNoTracking().Where(row => row.ReversesId == null && !db.MoneyOpenings.Any(undo => undo.ReversesId == row.Id));

    /// <summary>The opening debts to suppliers nobody took back.</summary>
    public static IQueryable<SupplierOpeningDebt> StandingSupplierDebts(this PaymentsDbContext db) =>
        db.SupplierOpeningDebts.AsNoTracking()
            .Where(row => row.ReversesDebtId == null && !db.SupplierOpeningDebts.Any(undo => undo.ReversesDebtId == row.Id));

    /// <summary>The old debts that are not taken back.</summary>
    public static IQueryable<CustomerOpeningDebt> StandingDebts(this PaymentsDbContext db) =>
        db.CustomerOpeningDebts.AsNoTracking()
            .Where(row => row.ReversesDebtId == null && !db.CustomerOpeningDebts.Any(undo => undo.ReversesDebtId == row.Id));

    /// <summary>The old advances of customers that are not taken back. No row of money: it is inside the opening figures.</summary>
    public static IQueryable<CustomerOpeningAdvance> StandingOpeningAdvances(this PaymentsDbContext db) =>
        db.CustomerOpeningAdvances.AsNoTracking()
            .Where(row => row.ReversesId == null && !db.CustomerOpeningAdvances.Any(undo => undo.ReversesId == row.Id));

    /// <summary>All cash rows, undone ones and their undos included, with the amount as its table stores it.</summary>
    public static IQueryable<CashRow> CashRows(this PaymentsDbContext db) =>
        db.AllMoneyRows().Where(row => row.Method == PaymentMethods.Cash);

    /// <summary>The same for every way of paying. A transfer is two rows, one where the money left and one where it came.</summary>
    public static IQueryable<CashRow> AllMoneyRows(this PaymentsDbContext db) =>
        db.Payments
            .Select(row => new CashRow { WarehouseId = row.WarehouseId, Method = row.Method, Date = row.PaymentDate, Kind = TillMoves.Payment, Amount = row.Amount })
            .Concat(db.Refunds
                .Select(row => new CashRow { WarehouseId = row.WarehouseId, Method = row.Method, Date = row.RefundDate, Kind = TillMoves.Refund, Amount = row.Amount }))
            .Concat(db.MoneyOut.Where(row => row.Kind == MoneyOutKinds.Expense)
                .Select(row => new CashRow { WarehouseId = row.WarehouseId, Method = row.Method, Date = row.Date, Kind = TillMoves.Expense, Amount = row.Amount }))

            // A transfer between two tills is two rows here, one per till, and they add up to nothing.
            .Concat(db.MoneyOut.Where(row => row.Kind == MoneyOutKinds.Transfer)
                .Select(row => new CashRow { WarehouseId = row.WarehouseId, Method = row.Method, Date = row.Date, Kind = TillMoves.TransferOut, Amount = row.Amount }))
            .Concat(db.MoneyOut.Where(row => row.Kind == MoneyOutKinds.Transfer)
                .Select(row => new CashRow { WarehouseId = row.TargetWarehouseId, Method = row.TargetMethod!, Date = row.Date, Kind = TillMoves.TransferIn, Amount = row.Amount }))
            .Concat(db.MoneyOut.Where(row => row.Kind == MoneyOutKinds.OwnerIn)
                .Select(row => new CashRow { WarehouseId = row.WarehouseId, Method = row.Method, Date = row.Date, Kind = TillMoves.OwnerIn, Amount = row.Amount }))
            .Concat(db.MoneyOut.Where(row => row.Kind == MoneyOutKinds.OwnerOut)
                .Select(row => new CashRow { WarehouseId = row.WarehouseId, Method = row.Method, Date = row.Date, Kind = TillMoves.OwnerOut, Amount = row.Amount }))
            .Concat(db.MoneyOut.Where(row => row.Kind == MoneyOutKinds.Supplier)
                .Select(row => new CashRow { WarehouseId = row.WarehouseId, Method = row.Method, Date = row.Date, Kind = TillMoves.Supplier, Amount = row.Amount }))
            .Concat(db.OrderAdvances.Where(row => row.Kind == AdvanceKinds.Received)
                .Select(row => new CashRow { WarehouseId = row.WarehouseId, Method = row.Method, Date = row.Date, Kind = TillMoves.AdvanceIn, Amount = row.Amount }))
            .Concat(db.OrderAdvances.Where(row => row.Kind == AdvanceKinds.Refund)
                .Select(row => new CashRow { WarehouseId = row.WarehouseId, Method = row.Method, Date = row.Date, Kind = TillMoves.AdvanceBack, Amount = row.Amount }))
            .Concat(db.MoneyOpenings
                .Select(row => new CashRow { WarehouseId = row.WarehouseId, Method = row.Method, Date = row.Date, Kind = TillMoves.Opening, Amount = row.Amount }));

    /// <summary>What the program says is in one till now; null is the cash of no shop.</summary>
    public static async Task<decimal> TillBalanceAsync(this PaymentsDbContext db, Guid? till, CancellationToken cancellationToken)
    {
        var sums = await db.CashRows()
            .Where(row => row.WarehouseId == till)
            .GroupBy(row => row.Kind)
            .Select(group => new { Kind = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        return sums.Sum(sum => TillMoves.Sign(sum.Kind) * sum.Amount);
    }

    /// <summary>
    /// The rows dated before <paramref name="date"/> that stand in the way of a start on it. A row taken back before it as well adds
    /// nothing to what was there on that day, so it does not.
    /// </summary>
    public static IQueryable<DatedRow> StandingBefore(this PaymentsDbContext db, DateOnly date) =>
        db.Payments
            .Where(row => row.PaymentDate < date && row.ReversesPaymentId == null
                && !db.Payments.Any(undo => undo.ReversesPaymentId == row.Id && undo.PaymentDate < date))
            .Select(row => new DatedRow { WarehouseId = row.WarehouseId, Date = row.PaymentDate, Method = row.Method })
            .Concat(db.Refunds
                .Where(row => row.RefundDate < date && row.ReversesRefundId == null
                    && !db.Refunds.Any(undo => undo.ReversesRefundId == row.Id && undo.RefundDate < date))
                .Select(row => new DatedRow { WarehouseId = row.WarehouseId, Date = row.RefundDate, Method = row.Method }))
            .Concat(db.MoneyOut
                .Where(row => row.Date < date && row.ReversesId == null
                    && !db.MoneyOut.Any(undo => undo.ReversesId == row.Id && undo.Date < date))
                .Select(row => new DatedRow { WarehouseId = row.WarehouseId, Date = row.Date, Method = row.Method }))

            // Where a transfer went needs a start as much as where it came from.
            .Concat(db.MoneyOut
                .Where(row => row.Date < date && row.ReversesId == null && row.TargetMethod != null
                    && !db.MoneyOut.Any(undo => undo.ReversesId == row.Id && undo.Date < date))
                .Select(row => new DatedRow { WarehouseId = row.TargetWarehouseId, Date = row.Date, Method = row.TargetMethod! }))
            .Concat(db.OrderAdvances
                .Where(row => row.Date < date && row.ReversesId == null
                    && !db.OrderAdvances.Any(undo => undo.ReversesId == row.Id && undo.Date < date))
                .Select(row => new DatedRow { WarehouseId = row.WarehouseId, Date = row.Date, Method = row.Method }));
}
