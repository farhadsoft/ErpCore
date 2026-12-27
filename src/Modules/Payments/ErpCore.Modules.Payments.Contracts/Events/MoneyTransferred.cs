using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Cash taken to the bank or fetched from it, published in the transaction that recorded it. The ledger posts the entry from this: the
/// receiving account up, the other one down. Cash moved between two tills publishes nothing, because the cash account stays as it is.
/// <see cref="Amount"/> is positive, and the comment the user typed is not here: it may name a person.
/// </summary>
public sealed record MoneyTransferred(
    Guid TransferId,
    TenantId TenantId,
    string Number,
    DateOnly TransferDate,
    string FromMethod,
    string ToMethod,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
