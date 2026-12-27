using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Domain;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>What the ledger books a row of <c>payments.money_out</c> as. A transfer between two tills is booked as nothing.</summary>
internal static class MoneyOutBooks
{
    public static string SourceType(string kind, bool undo) => (kind, undo) switch
    {
        (MoneyOutKinds.Expense, false) => LedgerSourceTypes.Expense,
        (MoneyOutKinds.Expense, true) => LedgerSourceTypes.ExpenseReversal,
        (MoneyOutKinds.Transfer, false) => LedgerSourceTypes.Transfer,
        (MoneyOutKinds.Transfer, true) => LedgerSourceTypes.TransferReversal,
        (MoneyOutKinds.OwnerIn or MoneyOutKinds.OwnerOut, false) => LedgerSourceTypes.OwnerMoney,
        (MoneyOutKinds.OwnerIn or MoneyOutKinds.OwnerOut, true) => LedgerSourceTypes.OwnerMoneyReversal,
        (MoneyOutKinds.Supplier, false) => LedgerSourceTypes.SupplierPayment,
        (MoneyOutKinds.Supplier, true) => LedgerSourceTypes.SupplierPaymentReversal,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of money paid out."),
    };
}
