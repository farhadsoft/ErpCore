using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// The body of a payment to a supplier, as the request sent it. <see cref="Owed"/> is the debt the screen showed when the user decided.
/// </summary>
internal sealed record SupplierPaymentInput(
    Guid SupplierId,
    string? Date,
    string? Method,
    Guid? WarehouseId,
    decimal Amount,
    decimal Owed,
    Guid? EmployeeId = null,
    string? Comment = null);

/// <summary>What the list of payments to suppliers is narrowed to; every part is optional and the dates are inclusive.</summary>
internal sealed record SupplierPaymentFilter(DateOnly? From, DateOnly? To, Guid? SupplierId, string? Method = null);

internal sealed record SupplierPaymentView(MoveDetails Details, Guid SupplierId, string SupplierName, MoneyPlace Place);

/// <summary>One page of the payments to suppliers; <see cref="Next"/> is null on the last one.</summary>
internal sealed record SupplierPaymentPage(IReadOnlyList<SupplierPaymentView> Rows, PaymentCursor? Next);

/// <summary>Whom the company owes. <see cref="Suppliers"/> does not count the row of goods nobody was named for.</summary>
internal sealed record PayablesView(decimal Total, int Suppliers, IReadOnlyList<PayableRow> Rows, string Currency);

/// <summary>
/// One supplier the company owes, or with no id the receipts that name none. <see cref="Receipts"/> counts the unpaid ones and
/// <see cref="Since"/> is the date of the oldest debt still open.
/// </summary>
internal sealed record PayableRow(Guid? SupplierId, string? SupplierName, int Receipts, DateOnly? Since, decimal Owed);

/// <summary>One supplier with every debt still open, in the order payments close them.</summary>
internal sealed record PayableDetails(
    Guid SupplierId, string SupplierName, decimal Owed, DateOnly? Since, IReadOnlyList<OpenDebtView> Debts, string Currency);

/// <summary>One open debt. The opening debt has no document, number or warehouse.</summary>
internal sealed record OpenDebtView(
    string Kind,
    Guid Id,
    string? Number,
    DateOnly Date,
    Guid? WarehouseId,
    string? WarehouseName,
    decimal Amount,
    decimal Paid,
    decimal Owed);

/// <summary>What an open debt comes from.</summary>
internal static class OpenDebtKinds
{
    public const string Opening = "opening";

    public const string Receipt = "receipt";
}

/// <summary>Whom the company owes for goods, and the money it pays them. A payment is recorded once, taken back by a second row, never edited.</summary>
internal interface ISupplierPaymentService
{
    Task<Result<PayablesView>> PayablesAsync(CancellationToken cancellationToken);

    Task<Result<PayableDetails>> PayableAsync(Guid supplierId, CancellationToken cancellationToken);

    Task<Result<SupplierPaymentView>> PayAsync(SupplierPaymentInput input, CancellationToken cancellationToken);

    Task<Result<SupplierPaymentView>> ReverseAsync(ReversalInput input, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<SupplierPaymentView>>> ListAsync(SupplierPaymentFilter filter, CancellationToken cancellationToken);

    /// <summary>The rows of <see cref="ListAsync"/> behind <paramref name="after"/>, at most <paramref name="size"/> of them.</summary>
    Task<Result<SupplierPaymentPage>> ListPageAsync(
        SupplierPaymentFilter filter, int size, PaymentCursor? after, CancellationToken cancellationToken);

    /// <summary>What the rows of <see cref="ListAsync"/> add up to, by method.</summary>
    Task<Result<MethodTotals>> TotalsAsync(SupplierPaymentFilter filter, CancellationToken cancellationToken);
}
