using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// The cash of a till or the money in the bank a company starts with, published in the transaction that recorded it: cash or bank up
/// against the opening balances. <see cref="Amount"/> is positive; an opening of zero has nothing to post and is not published.
/// </summary>
public sealed record OpeningMoneyRecorded(
    Guid OpeningId,
    TenantId TenantId,
    DateOnly OpeningDate,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
