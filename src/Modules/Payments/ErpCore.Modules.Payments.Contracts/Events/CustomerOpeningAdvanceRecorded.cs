using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Money a customer had paid in advance before the company started keeping money here, published in the transaction that typed it in:
/// the opening balances account against what the company owes customers who paid early. No money moves: it is already inside the opening
/// figures of the tills and the bank. The ledger posts the entry from this, on <see cref="EntryDate"/> (the money start date).
/// <see cref="Number"/> is the number of the old document, or the words that stand for an advance without one.
/// </summary>
public sealed record CustomerOpeningAdvanceRecorded(
    Guid AdvanceId,
    TenantId TenantId,
    Guid CustomerId,
    string Number,
    DateOnly EntryDate,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
