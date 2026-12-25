using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Contracts;

/// <summary>What the payments module and the reports need from the sales documents, and nothing else: no cross-schema reads.</summary>
public interface ISalesInvoiceQuery
{
    /// <summary>The posted invoice, or null when it does not exist in the current company, is a draft, or is a credit note.</summary>
    Task<InvoiceBalanceInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken);

    /// <summary>
    /// The posted invoices and credit notes whose issue date is in [<paramref name="from"/>, <paramref name="to"/>], oldest first;
    /// either bound null means unbounded. Drafts are never included, because they are not a sale yet.
    /// </summary>
    Task<IReadOnlyList<PostedDocumentInfo>> PostedAsync(DateOnly? from, DateOnly? until, CancellationToken cancellationToken);

    /// <summary>
    /// The lines of those documents, with the document's date, customer and kind, so a report groups without a second read. A line's
    /// amounts are positive on a credit note too: the document's <see cref="PostedDocumentInfo.Kind"/> says which way they count.
    /// <paramref name="warehouseIds"/> keeps the documents of those warehouses, and an empty set keeps none; null keeps every document.
    /// </summary>
    Task<IReadOnlyList<PostedLineInfo>> PostedLinesAsync(
        DateOnly? from,
        DateOnly? until,
        IReadOnlyCollection<Guid>? warehouseIds,
        CancellationToken cancellationToken);

    /// <summary>
    /// At most <paramref name="limit"/> invoices and credit notes of the current company whose number contains
    /// <paramref name="text"/>, case-insensitively, newest first. Only a posted document has a number, so a draft is never a hit.
    /// <paramref name="warehouseIds"/> keeps the documents of those warehouses, for a member limited to some locations (GH #620);
    /// null keeps every document.
    /// </summary>
    Task<IReadOnlyList<DocumentSearchHit>> SearchByNumberAsync(
        string text,
        int limit,
        IReadOnlyCollection<Guid>? warehouseIds,
        CancellationToken cancellationToken);

    /// <summary>
    /// The ids among <paramref name="invoiceIds"/> whose document was issued from one of <paramref name="warehouseIds"/>, asked in
    /// one batch for a list that filters another module's rows by their invoice's shop (GH #620).
    /// </summary>
    Task<IReadOnlySet<Guid>> InWarehousesAsync(
        IReadOnlyCollection<Guid> invoiceIds,
        IReadOnlyCollection<Guid> warehouseIds,
        CancellationToken cancellationToken);
}

/// <summary>
/// One document a search found; <see cref="Kind"/> is one of <see cref="SalesDocumentKinds"/>, and <see cref="BuyerName"/> is the
/// name printed on the document at posting.
/// </summary>
public sealed record DocumentSearchHit(Guid Id, string Kind, string Number, DateOnly IssueDate, Guid CustomerId, string? BuyerName);

/// <summary>
/// The gross of a posted invoice and the gross of the posted credit notes that corrected it, both positive;
/// <see cref="LatestCreditNoteDate"/> is the latest issue date of those notes, or null without one. <see cref="WarehouseId"/> is the
/// shop that sold, or null when the invoice names none.
/// </summary>
public sealed record InvoiceBalanceInfo(
    Guid InvoiceId,
    string Number,
    Guid CustomerId,
    Money Gross,
    Money Credited,
    DateOnly? LatestCreditNoteDate,
    Guid? WarehouseId);

/// <summary>
/// One posted invoice or credit note as the reports read it. <see cref="DueDate"/> is what the receivables report ages against; a
/// credit note carries its issue date, because it is never paid.
/// </summary>
public sealed record PostedDocumentInfo(
    Guid Id,
    string Kind,
    Guid? CorrectsInvoiceId,
    string? Number,
    Guid CustomerId,
    DateOnly IssueDate,
    DateOnly? DueDate,
    string Currency,
    decimal Net,
    decimal Vat,
    decimal Gross);

/// <summary>
/// One line of a posted document, as stored at posting (the product's name is the snapshot, not a live reference).
/// <see cref="Quantity"/> is 0 on a credit note that only lowers a price. <see cref="WarehouseId"/> is the shop, or null when the
/// document names none. <see cref="OriginalSaleDate"/> is the sale date of the invoice a credit note corrects, null on an invoice: a
/// return is priced on the day of its sale, not on its own <see cref="SaleDate"/>. <see cref="ProductKind"/> is the kind stored on the
/// line (Catalog's <c>goods</c> or <c>service</c>): a service has no cost.
/// </summary>
public sealed record PostedLineInfo(
    Guid InvoiceId,
    string Kind,
    Guid CustomerId,
    DateOnly IssueDate,
    Guid ProductId,
    string ProductName,
    decimal Quantity,
    string VatRateCode,
    decimal Net,
    decimal Vat,
    decimal Gross,
    string Currency,
    string UnitCode,
    Guid? WarehouseId,
    DateOnly SaleDate,
    DateOnly? OriginalSaleDate,
    string ProductKind);

/// <summary>The two kinds a posted document can be; the reports sum a credit note negative.</summary>
public static class SalesDocumentKinds
{
    public const string Invoice = "invoice";

    public const string CreditNote = "credit_note";
}
