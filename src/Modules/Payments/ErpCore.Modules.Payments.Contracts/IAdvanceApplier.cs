using System.Data.Common;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Uses money held on a customer order to pay an invoice made from it. Sales asks while it posts the invoice, holding the order's lock,
/// which every advance write takes too. Using the money needs no right of its own: whoever took it had one.
/// </summary>
public interface IAdvanceApplier
{
    /// <summary>
    /// Records the use on the caller's transaction and never commits it; the caller publishes the event with its own. Null when the order
    /// holds no money or the invoice has nothing it may pay. Refused when money is held and the invoice's customer or warehouse is not
    /// the one the money was taken for.
    /// </summary>
    Task<Result<AdvanceApplied?>> ApplyAsync(AdvanceUse use, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>What <see cref="ApplyAsync"/> would use now, or its refusal. It writes nothing. The amount is for whoever may read payments.</summary>
    Task<Result<Money>> PreviewAsync(AdvanceUse use, CancellationToken cancellationToken);
}

/// <summary>
/// One invoice that asks for its order's money. <paramref name="Ceiling"/> is the most it may use: the part of it that sells what the
/// order still had open, at no more than the order's prices.
/// </summary>
public sealed record AdvanceUse(Guid OrderId, Guid InvoiceId, Guid CustomerId, Guid WarehouseId, DateOnly IssueDate, Money Ceiling);
