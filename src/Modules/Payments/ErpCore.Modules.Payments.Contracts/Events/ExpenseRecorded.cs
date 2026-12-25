using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// An expense paid from a till or the bank, published in the transaction that recorded it: an expense account up, cash or bank down.
/// The ledger posts the entry from this. <see cref="Amount"/> is positive and gross, <see cref="Category"/> is the code of an
/// expense article (one of <see cref="ExpenseCategories"/> or the company's own), and the comment the user typed is not here: it may name a person.
/// </summary>
public sealed record ExpenseRecorded(
    Guid ExpenseId,
    TenantId TenantId,
    string Number,
    string Category,
    DateOnly ExpenseDate,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
