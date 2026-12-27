using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// What the company already owed a supplier on the day it started keeping money here, published in the transaction that typed it in. The
/// ledger books it on <see cref="EntryDate"/> (the money start date), the opening balances account against the debts to suppliers.
/// </summary>
public sealed record SupplierOpeningDebtRecorded(
    Guid DebtId,
    TenantId TenantId,
    Guid SupplierId,
    DateOnly EntryDate,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
