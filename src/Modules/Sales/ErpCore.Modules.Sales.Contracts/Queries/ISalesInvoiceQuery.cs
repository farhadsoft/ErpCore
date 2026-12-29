using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Contracts;

/// <summary>What the payments module and the reports need from the sales documents, and nothing else: no cross-schema reads.</summary>
public interface ISalesInvoiceQuery
{
    /// <summary>The posted invoice, or null when it does not exist in the current company, is a draft, or is a credit note.</summary>
    Task<InvoiceBalanceInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken);

    /// <summary>
    /// The posted invoices of the current company among <paramref name="invoiceIds"/>, each as <see cref="GetAsync"/> reads it, in no
    /// particular order, read in one batch.
    /// </summary>
    Task<IReadOnlyList<InvoiceBalanceInfo>> GetManyAsync(IReadOnlyCollection<Guid> invoiceIds, CancellationToken cancellationToken);

    /// <summary>
    /// Every posted invoice of one customer with what its posted credit notes took off it, whichever shop sold, in no particular order:
    /// what the customer's debt is added up from.
    /// </summary>
    Task<IReadOnlyList<CustomerInvoiceInfo>> OfCustomerAsync(Guid customerId, CancellationToken cancellationToken);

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
    /// The lines <see cref="PostedLinesAsync"/> gives, added up in the database per month, customer or product. One group has a row for
    /// every currency and unit in it, and its lines without a quantity stand apart, so the caller decides what may be added together.
    /// </summary>
    Task<IReadOnlyList<PostedTotalInfo>> PostedTotalsAsync(PostedTotalsQuery query, CancellationToken cancellationToken);

    /// <summary>One row for each document <see cref="PostedLinesAsync"/> gives a line of, for every shop, in no order.</summary>
    Task<IReadOnlyList<PostedNetInfo>> PostedNetsAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken);

    /// <summary>
    /// The net of the lines <see cref="PostedLinesAsync"/> gives for every shop, added up per month of the issue date and currency in
    /// the database, credit notes taken off. A month without a document is not in the list.
    /// </summary>
    Task<IReadOnlyList<MonthlyNet>> NetByMonthAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken);

    /// <summary>
    /// Every posted invoice and credit note issued on or before <paramref name="until"/>, one row each: what of
    /// <see cref="PostedAsync"/> a sum of the debts needs, in no order. The rows come as they are read, so that a reader who adds them
    /// up never holds them all.
    /// </summary>
    IAsyncEnumerable<InvoiceDebtInfo> DebtsAsync(DateOnly until, CancellationToken cancellationToken);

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
/// One posted invoice of a customer: <see cref="Gross"/> and <see cref="Credited"/> are both positive, and <see cref="WarehouseId"/>
/// is null when the invoice names no shop.
/// </summary>
public sealed record CustomerInvoiceInfo(
    Guid InvoiceId,
    string Number,
    DateOnly IssueDate,
    Money Gross,
    Money Credited,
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

/// <summary>What the lines are added up by; the other keys of <see cref="PostedTotalInfo"/> stay null.</summary>
public enum PostedTotalsBy
{
    Month,
    Customer,
    Product,
}

/// <summary>
/// Which lines to add up, and by what. A null <see cref="CustomerId"/>, <see cref="ProductId"/> or <see cref="WarehouseIds"/> keeps
/// every line; an empty set of warehouses keeps none.
/// </summary>
public sealed record PostedTotalsQuery(
    DateOnly From,
    DateOnly Until,
    PostedTotalsBy By,
    Guid? CustomerId = null,
    Guid? ProductId = null,
    IReadOnlyCollection<Guid>? WarehouseIds = null);

/// <summary>
/// The sum of the lines of one month, customer or product that share a currency and a unit, credit notes taken off.
/// <see cref="Month"/> is the first day of the month. <see cref="ProductName"/> is the snapshot on the product's latest line.
/// <see cref="Counted"/> is false for the lines whose quantity is 0, such as a price change: their unit says nothing about the
/// quantity. <see cref="HasVat"/> says that a line carries VAT, also where the sum of it is 0.
/// </summary>
public sealed record PostedTotalInfo(
    DateOnly? Month,
    Guid? CustomerId,
    Guid? ProductId,
    string? ProductName,
    string Currency,
    string UnitCode,
    bool Counted,
    decimal Quantity,
    decimal Net,
    decimal Vat,
    decimal Gross,
    bool HasVat);

/// <summary>
/// The net of one posted document, negative on a credit note. <see cref="HasValue"/> is false when every line of it has a gross of 0.
/// </summary>
public readonly record struct PostedNetInfo(Guid InvoiceId, string Currency, decimal Net, bool HasValue);

/// <summary>The net sold in one month in one currency; <see cref="Month"/> is its first day.</summary>
public sealed record MonthlyNet(DateOnly Month, string Currency, decimal Net);

/// <summary>
/// One posted document as a part of an invoice's debt. An invoice adds its gross and brings the day its debt is due (the issue date
/// without one); a credit note takes its gross off the invoice it corrects, so its <see cref="Amount"/> is negative, and
/// <see cref="Due"/> is null. <see cref="DocumentId"/> is the document's own id, the one the ledger books it under.
/// </summary>
public readonly record struct InvoiceDebtInfo(
    Guid DocumentId,
    Guid InvoiceId,
    Guid CustomerId,
    DateOnly? Due,
    string Currency,
    decimal Amount);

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
