using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Money the owner put into a till or the bank (<see cref="MoneyIn"/>) or took out of it, published in the transaction that recorded it.
/// It is neither a sale nor an expense. <see cref="Amount"/> is positive both ways, and the comment the user typed is not here.
/// </summary>
public sealed record OwnerMoneyRecorded(
    Guid OwnerMoneyId,
    TenantId TenantId,
    string Number,
    DateOnly MoneyDate,
    bool MoneyIn,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
