using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// A received advance, or one given back, undone as a mistake; published in the transaction that recorded the reversal row. The ledger
/// books the opposite of the original's own entry. <see cref="OriginalKind"/> is one of <see cref="AdvanceKinds"/> and says which of the
/// two the original was. <see cref="Amount"/> is positive; the reason the user typed is not here and goes into no message.
/// Exactly one of <see cref="OrderId"/> and <see cref="OpeningAdvanceId"/> is set; an old advance is only ever the source of a give-back.
/// </summary>
public sealed record AdvanceReversed(
    Guid ReversalId,
    TenantId TenantId,
    Guid OriginalAdvanceId,
    string OriginalKind,
    Guid? OrderId,
    DateOnly ReversalDate,
    string Method,
    Money Amount,
    Guid? ActorUserId,
    Guid? OpeningAdvanceId = null) : ICompanyEvent;

/// <summary>What an <see cref="AdvanceReversed"/> takes back.</summary>
public static class AdvanceKinds
{
    /// <summary>The original was published as <see cref="AdvanceReceived"/>.</summary>
    public const string Received = "received";

    /// <summary>The original was published as <see cref="AdvanceRefunded"/>.</summary>
    public const string Refund = "refund";
}
