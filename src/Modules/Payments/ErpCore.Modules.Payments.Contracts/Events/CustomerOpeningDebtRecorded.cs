using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// A debt a customer already had on the day the company started keeping money here, published in the transaction that typed it in:
/// receivables up, the opening balances account against it. The ledger posts the entry from this, on <see cref="EntryDate"/> (the money
/// start date), and it names the user who typed it. <see cref="Number"/> is the number of the old document, from the company's earlier
/// books.
/// </summary>
public sealed record CustomerOpeningDebtRecorded(
    Guid DebtId,
    TenantId TenantId,
    Guid CustomerId,
    string Number,
    DateOnly EntryDate,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
