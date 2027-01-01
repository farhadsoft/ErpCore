using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;
using ErpCore.Modules.Sales.Domain;

namespace ErpCore.Modules.Sales.Application;

/// <summary>
/// Draft orders and invoices, the credit note that corrects a posted invoice, and the posting that turns a draft into a numbered
/// document. Every method returns a <see cref="Result"/> failure for an expected refusal; exceptions stay for faults.
/// </summary>
internal interface ISalesService
{
    Task<Result<IReadOnlyList<OrderView>>> ListOrdersAsync(OrderFilter filter, CancellationToken cancellationToken);

    Task<Result<OrderView>> GetOrderAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<OrderView>> CreateOrderAsync(OrderInput input, CancellationToken cancellationToken);

    Task<Result<OrderView>> UpdateOrderAsync(Guid id, OrderInput input, CancellationToken cancellationToken);

    Task<Result> DeleteOrderAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<InvoiceView>> InvoiceOrderAsync(Guid id, InvoiceOrderInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Sends goods of a customer order to the order's warehouse by a transfer from <see cref="OrderTransferInput.FromWarehouseId"/>,
    /// which is one of the caller's locations. At most what is still left to send.
    /// </summary>
    Task<Result<OrderSentView>> TransferOrderAsync(Guid id, OrderTransferInput input, CancellationToken cancellationToken);

    /// <summary>
    /// The orders of every shop that still have goods to send, newest first; <paramref name="cursor"/> is the last id of a page. A page
    /// shorter than <paramref name="limit"/> is the last one.
    /// </summary>
    Task<IReadOnlyList<TransferableOrderView>> ListTransferableOrdersAsync(int limit, Guid? cursor, CancellationToken cancellationToken);

    /// <summary>Marks (or unmarks) a draft order for deletion; a marked order is not invoiced until it is unmarked.</summary>
    Task<Result<OrderView>> SetOrderDeletionMarkAsync(Guid id, bool marked, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<InvoiceView>>> ListInvoicesAsync(InvoiceFilter filter, CancellationToken cancellationToken);

    /// <summary>How many documents the filter matches; no row is read, and the cursor and the limit do not count.</summary>
    Task<Result<int>> CountInvoicesAsync(InvoiceFilter filter, CancellationToken cancellationToken);

    Task<Result<InvoiceView>> GetInvoiceAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// What a draft invoice asks of its warehouse against what is free there: per goods product, the requested quantity, the
    /// balance, what other open documents reserve, and the free rest. It warns only; posting never reads it.
    /// </summary>
    Task<Result<InvoiceAvailabilityView>> InvoiceAvailabilityAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// What posting this sale would be refused for lack of stock, asked before the money is taken (ERPCO-801): success when the
    /// goods are there. It writes nothing; posting still checks. <paramref name="input"/> is the sale on screen, saved or not.
    /// </summary>
    Task<Result> CheckStockAsync(InvoiceInput input, CancellationToken cancellationToken);

    /// <summary>The same for a stored draft, as its list posts it; the refusal names the draft as posting's does.</summary>
    Task<Result> CheckStockAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<InvoiceView>> CreateInvoiceAsync(InvoiceInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Prices an invoice body the way <see cref="CreateInvoiceAsync"/> would and returns the money only: it writes nothing (no row,
    /// number, idempotency record or event). It needs the issue date and active products; customer and warehouse change no amount.
    /// </summary>
    Task<Result<InvoicePreview>> PreviewInvoiceAsync(InvoiceInput input, CancellationToken cancellationToken);

    Task<Result<InvoiceView>> UpdateInvoiceAsync(Guid id, InvoiceInput input, CancellationToken cancellationToken);

    /// <summary>What a credit note would credit, computed as the create computes it and saved nowhere (ERPCO-804).</summary>
    Task<Result<InvoicePreview>> PreviewCreditNoteAsync(Guid invoiceId, CreditNoteInput input, CancellationToken cancellationToken);

    Task<Result<InvoiceView>> CreateCreditNoteAsync(Guid invoiceId, CreditNoteInput input, CancellationToken cancellationToken);

    /// <summary>Marks (or unmarks) a draft invoice or credit note for deletion; a marked draft is not posted until it is unmarked.</summary>
    Task<Result<InvoiceView>> SetInvoiceDeletionMarkAsync(Guid id, bool marked, CancellationToken cancellationToken);

    /// <summary>
    /// Numbers the document, moves the stock, snapshots the parties and publishes the event the ledger posts from.
    /// <paramref name="version"/> is the draft's as the caller saw it: a draft changed since is refused. <paramref name="payment"/> is for
    /// an invoice of a shop's retail buyer, which is posted only when nothing is left to pay; the caller holds the right to record it.
    /// </summary>
    Task<Result<InvoiceView>> PostAsync(
        Guid invoiceId,
        Guid? employeeId,
        int? version,
        InvoicePaymentInput? payment,
        CancellationToken cancellationToken);

    /// <summary>The company's price lists, for the list a document names.</summary>
    Task<IReadOnlyList<PriceListInfo>> ListPriceListsAsync(CancellationToken cancellationToken);

    /// <summary>At which prices the signed-in member may sell.</summary>
    Task<SellingRule> PriceRuleAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The prices of 1 to <see cref="PriceLookup.MaxProducts"/> products in one list on a date. A product the list has no price for on
    /// that date is absent from the answer.
    /// </summary>
    Task<Result<PriceLookup>> LookUpPricesAsync(Guid priceListId, IReadOnlyList<Guid> productIds, DateOnly on, CancellationToken cancellationToken);
}

/// <summary>
/// At which prices a member may sell, and the price list a new document of theirs starts with: a limited member's own, the default one for
/// a member held to the list, null when they have none.
/// </summary>
internal sealed record SellingRule(PriceRule Rule, Guid? PriceListId);

/// <summary>At which prices a member may sell.</summary>
internal enum PriceRule
{
    /// <summary>At any price: the right to change prices or to go below the lowest one, and no limit that binds.</summary>
    Free,

    /// <summary>Down to the lowest price their selling limit gives.</summary>
    Limit,

    /// <summary>At the price of the document's list only, without a discount.</summary>
    List,
}

/// <summary>
/// The payment sent with the posting of a counter sale; without a date the company's today. <paramref name="CallerReadsPayments"/> is
/// whether a refusal may tell the caller how the amount compares with what is left to pay when the sale is refused for its date anyway.
/// </summary>
internal sealed record InvoicePaymentInput(string Method, decimal Amount, DateOnly? Date, bool CallerReadsPayments = false);

/// <summary>
/// The prices found in one list, in its currency, keyed by product id. <paramref name="Lowest"/> is the lowest price the signed-in member
/// may sell each product at today, whatever list was asked for; null when nothing limits them.
/// </summary>
internal sealed record PriceLookup(
    string Currency,
    IReadOnlyDictionary<Guid, PriceListPrice> Prices,
    IReadOnlyDictionary<Guid, decimal>? Lowest = null,
    bool VatPayer = false,
    IReadOnlyDictionary<Guid, decimal>? WithVat = null)
{
    /// <summary>The ids travel in the address: 100 of them are about 4.7 KB, and Kestrel's request line holds 8 KB.</summary>
    public const int MaxProducts = 100;
}

internal sealed record OrderInput(
    Guid CustomerId,
    DateOnly OrderDate,
    IReadOnlyList<OrderLineInput>? Lines,
    int? Version = null,
    Guid? WarehouseId = null,
    string? Comment = null,
    Guid? PriceListId = null);

internal sealed record OrderLineInput(
    Guid ProductId,
    decimal Quantity,
    decimal UnitPrice,
    decimal? DiscountPercent,
    Guid? CharacteristicId = null);

/// <summary>
/// A sale from an order. Without <c>Lines</c> it takes everything still open on the order. <c>Version</c> is the order's, as the
/// caller saw it.
/// </summary>
internal sealed record InvoiceOrderInput(
    DateOnly IssueDate,
    DateOnly? SaleDate,
    Guid WarehouseId,
    IReadOnlyList<SellLineInput>? Lines = null,
    int? Version = null);

/// <summary>What to send from an order, and from where. The target is the order's warehouse.</summary>
internal sealed record OrderTransferInput(Guid FromWarehouseId, IReadOnlyList<SendLineInput> Lines);

/// <summary>One product to send; <paramref name="CharacteristicId"/> names its value when it tracks one.</summary>
internal sealed record SendLineInput(Guid ProductId, decimal Quantity, Guid? CharacteristicId = null);

/// <summary>
/// One order line to sell: how much of it, and optionally another price or discount than the order's. <c>UseTodayPrice</c> asks for
/// today's lower price (decision 85); the server finds the price, the caller never sends it.
/// </summary>
internal sealed record SellLineInput(
    Guid OrderLineId,
    decimal Quantity,
    decimal? UnitPrice = null,
    decimal? DiscountPercent = null,
    Guid? CharacteristicId = null,
    bool UseTodayPrice = false);

internal sealed record InvoiceInput(
    Guid CustomerId,
    DateOnly IssueDate,
    DateOnly? SaleDate,
    Guid WarehouseId,
    IReadOnlyList<InvoiceLineInput>? Lines,
    string? ExemptionBasis = null,
    DateOnly? DueDate = null,
    int? Version = null,
    string? Comment = null,
    Guid? PriceListId = null);

/// <summary>The money of an invoice body that was priced but not saved: the same lines and totals a created draft would store.</summary>
internal sealed record InvoicePreview(string Currency, IReadOnlyList<LineDraft> Lines, InvoiceTotals Totals, bool IsVatPayer);

/// <summary>One invoice line as it arrives: the rate is the product's, never the client's, so a price cannot pick its own tax.</summary>
internal sealed record InvoiceLineInput(
    Guid ProductId,
    decimal Quantity,
    decimal UnitPrice,
    decimal? DiscountPercent,
    Guid? CharacteristicId = null);

/// <summary>
/// A credit note names the invoice lines it corrects. A return (the default) says how much of each; a price change says the
/// new, lower unit price of each and covers everything still on the line. Discount and rate come from the original.
/// </summary>
internal sealed record CreditNoteInput(DateOnly? IssueDate, IReadOnlyList<CreditLineInput>? Lines, CreditKind Kind = CreditKind.Return);

internal sealed record CreditLineInput(Guid InvoiceLineId, decimal Quantity, decimal? NewUnitPrice = null);

/// <summary>
/// The journal filter. <c>Status</c> is <c>draft</c> (drafts not marked for deletion), <c>posted</c> or <c>marked</c> (drafts marked
/// for deletion); without it every document is listed. <c>From</c> and <c>To</c> bound the issue date (inclusive); <c>Query</c> matches the number, the buyer name
/// printed on a posted document, the current name of the customer or of a product on a line, case-insensitively, or, when it is an
/// amount, the total; <c>WarehouseId</c> is the issuing warehouse.
/// </summary>
internal sealed record InvoiceFilter(
    string? Kind,
    string? Status,
    Guid? CustomerId,
    int Limit,
    Guid? Cursor,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Query = null,
    Guid? WarehouseId = null,
    int MaxLimit = OrderFilter.PageMax,
    Guid? CorrectsInvoiceId = null);

/// <summary>
/// The order journal filter: <c>From</c> and <c>To</c> bound the order date (inclusive); <c>Query</c> matches the customer name;
/// <c>Status</c> is <c>draft</c> (not marked), <c>invoiced</c> or <c>marked</c>, and without it every order is listed.
/// </summary>
internal sealed record OrderFilter(
    int Limit,
    Guid? Cursor,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Query = null,
    Guid? CustomerId = null,
    string? Status = null,
    int MaxLimit = OrderFilter.PageMax,
    bool WithStates = false)
{
    /// <summary>The longest page a list route returns; an export raises <c>MaxLimit</c> to its row cap.</summary>
    public const int PageMax = 200;
}

internal sealed record OrderView(
    Guid Id,
    Guid CustomerId,
    DateOnly OrderDate,
    string Status,
    Guid? InvoiceId,
    IReadOnlyList<OrderLineView> Lines,
    int Version,
    string? CustomerName = null,
    bool MarkedForDeletion = false,
    Guid? WarehouseId = null,
    string? Comment = null,
    Guid? CreatedBy = null,
    Guid? PriceListId = null,
    string? PriceListName = null,
    string? Number = null,
    string? InvoiceNumber = null,
    IReadOnlyList<OrderInvoiceView>? Invoices = null,
    IReadOnlyList<OrderTransferView>? Transfers = null,
    string? Sold = null,
    string? Moved = null,
    OrderPaidView? Paid = null,
    IReadOnlyList<TransferableLineView>? ToSend = null);

/// <summary>
/// What is paid of an order: its state (<c>none</c>, <c>part</c>, <c>full</c>), the amount, and what the order comes to. Money: the wire
/// carries it only for a caller who may read payments.
/// </summary>
internal sealed record OrderPaidView(string State, decimal Amount, decimal Total);

/// <summary>One transfer sent from an order, as the order lists it.</summary>
internal sealed record OrderTransferView(Guid DocumentId, string Number, DateOnly DocumentDate, bool OnTheWay);

/// <summary>
/// The answer of a send, the whole of it: the warehouse member who asks sees no price and no customer, so neither is here, in a
/// replay or in a refusal.
/// </summary>
internal sealed record OrderSentView(Guid DocumentId, string Number);

/// <summary>
/// An order as the warehouse that sends its goods reads it, the whole of it: no price, discount, price list, customer, comment,
/// invoice, amount or state of payment or sale.
/// </summary>
internal sealed record TransferableOrderView(
    Guid Id,
    string Number,
    Guid WarehouseId,
    DateOnly OrderDate,
    IReadOnlyList<TransferableLineView> Lines);

/// <summary>One product and characteristic of goods of such an order.</summary>
/// <param name="Quantity">What was ordered.</param>
/// <param name="Moved">What the shop has taken in from the order's transfers.</param>
/// <param name="InTransit">What is on the way.</param>
/// <param name="LeftToSend">What may still be sent.</param>
internal sealed record TransferableLineView(
    Guid ProductId,
    string ProductName,
    Guid? CharacteristicId,
    string? Characteristic,
    decimal Quantity,
    decimal Moved,
    decimal InTransit,
    decimal LeftToSend);

/// <summary>One invoice made from an order, as the order lists it.</summary>
internal sealed record OrderInvoiceView(
    Guid Id,
    string? Number,
    string Status,
    DateOnly IssueDate,
    Guid WarehouseId,
    bool MarkedForDeletion);

/// <summary>
/// A draft invoice's stock check. <see cref="Short"/> is true when any line asks for more than is free; a posted invoice or a
/// credit note has no lines here, because its goods have already moved or are coming back.
/// </summary>
internal sealed record InvoiceAvailabilityView(Guid InvoiceId, Guid WarehouseId, IReadOnlyList<AvailabilityLineView> Lines)
{
    public bool Short => Lines.Any(line => line.Short);
}

/// <summary>
/// One goods product of the invoice, or one value of its characteristic: <see cref="Free"/> is the balance minus what other documents
/// reserve.
/// </summary>
internal sealed record AvailabilityLineView(
    Guid ProductId,
    string ProductName,
    decimal Requested,
    decimal OnHand,
    decimal ReservedByOthers,
    Guid? CharacteristicId = null,
    string? Characteristic = null)
{
    public decimal Free => OnHand - ReservedByOthers;

    public bool Short => Requested > Free;
}

/// <summary>An order stores ids only: the product's name and unit are read from the catalog when the order is answered.</summary>
internal sealed record OrderLineView(
    Guid Id,
    int LineNo,
    Guid ProductId,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    string? ProductName = null,
    string? UnitCode = null,
    decimal? OpenQuantity = null,
    Guid? CharacteristicId = null,
    string? Characteristic = null,
    decimal? TodayPrice = null);

internal sealed record InvoiceView(
    Guid Id,
    string Kind,
    string Status,
    string? Number,
    Guid? CorrectsInvoiceId,
    Guid? OrderId,
    Guid CustomerId,
    DateOnly IssueDate,
    DateOnly SaleDate,
    DateOnly? DueDate,
    Guid WarehouseId,
    string Currency,
    decimal Net,
    decimal Vat,
    decimal Gross,
    decimal Cost,
    decimal? ExemptAmount,
    string? ExemptionBasis,
    DateOnly? RetentionUntil,
    string? BuyerName,
    string? BuyerTaxId,
    string? BuyerAddress,
    string? SellerName,
    string? SellerTaxId,
    string? SellerAddress,
    DateTimeOffset? PostedAt,
    IReadOnlyList<InvoiceLineView> Lines,
    int Version,
    string? CustomerName = null,
    bool MarkedForDeletion = false,
    string? CreditKind = null,
    string? Comment = null,
    Guid? CreatedBy = null,
    Guid? PriceListId = null,
    string? PriceListName = null,
    Guid? EmployeeId = null,
    string? EmployeeName = null,
    string? OrderNumber = null,
    bool IsVatPayer = true,
    decimal? AdvanceToApply = null);

internal sealed record InvoiceLineView(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string ProductName,
    string ProductKind,
    string UnitCode,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    string VatRateCode,
    decimal VatPercent,
    decimal Net,
    decimal Vat,
    decimal Gross,
    decimal? UnitCost,
    decimal? NewUnitPrice = null,
    decimal? CreditableQuantity = null,
    decimal? CurrentUnitPrice = null,
    Guid? CharacteristicId = null,
    string? Characteristic = null);
