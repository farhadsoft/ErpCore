using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Advance money taken back from an invoice to its customer order or to the advance from the old program, published in the transaction
/// that recorded it. The ledger books the opposite of the application's own entry: receivables and customer advances both go up again.
/// <see cref="Amount"/> is positive. Exactly one of <see cref="OrderId"/> and <see cref="OpeningAdvanceId"/> is set.
/// </summary>
public sealed record AdvanceApplicationReversed(
    Guid ReversalId,
    TenantId TenantId,
    Guid OriginalApplicationId,
    Guid? OrderId,
    Guid InvoiceId,
    DateOnly ReversalDate,
    Money Amount,
    Guid? ActorUserId,
    Guid? OpeningAdvanceId = null) : ICompanyEvent;
