using System.ComponentModel.DataAnnotations.Schema;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Sales.Domain;

internal enum InvoiceKind
{
    Invoice,
    CreditNote,
}

/// <summary>
/// What a credit note corrects. A return takes goods back into stock at their issue cost; a price change (art. 163) lowers the
/// price of what is still on the invoice and moves no stock. Null on an invoice and on credit notes posted before the kinds existed,
/// which were all returns.
/// </summary>
internal enum CreditKind
{
    Return,
    Price,
}

internal enum InvoiceStatus
{
    Draft,
    Posted,
}

/// <summary>
/// A sales invoice or the credit note that corrects one. A draft is editable and carries no number; posting it fixes the number from
/// <c>Numbering</c>, the totals, the buyer and seller snapshots and the issue cost, and from then on nothing changes (a correction is
/// a credit note, never an edit). The totals are recomputed on every draft edit by <see cref="VatCalculator"/> and once more at
/// posting, so a rate that changed between the two is caught before the document gets a number.
/// </summary>
internal sealed class Invoice : ITenantOwned, ICustomFields
{
    /// <summary>
    /// The payment term of a draft when neither the document nor the company's settings state one (GH #74): 14 days, the common
    /// European default. A credit note always starts with it.
    /// </summary>
    public const int DefaultTermDays = 14;

    // EF Core materializes the entity through this constructor and the private setters.
    private Invoice()
    {
        Currency = "PLN";
        Custom = "{}";
    }

    public InvoiceId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public InvoiceKind Kind { get; private set; }

    public InvoiceStatus Status { get; private set; }

    public string? Number { get; private set; }

    /// <summary>The posted invoice this credit note corrects; null on an invoice.</summary>
    public InvoiceId? CorrectsInvoiceId { get; private set; }

    /// <summary>What a credit note corrects; null on an invoice and on a credit note posted before the kinds existed (a return).</summary>
    public CreditKind? CreditKind { get; private set; }

    /// <summary>A credit note that lowers prices: it moves no stock and no quantity.</summary>
    public bool IsPriceChange => Kind == InvoiceKind.CreditNote && CreditKind == Domain.CreditKind.Price;

    /// <summary>The order this invoice was created from; null when it was entered directly.</summary>
    public SalesOrderId? OrderId { get; private set; }

    public Guid CustomerId { get; private set; }

    public DateOnly IssueDate { get; private set; }

    /// <summary>The date the supply happened. Free on a Polish invoice: before or after the issue date, and fixed at posting.</summary>
    public DateOnly SaleDate { get; private set; }

    /// <summary>
    /// The date the customer should pay by: what the receivables report ages against. Entered on the draft, defaulting to the issue
    /// date plus the common 14-day term; a credit note is never paid, so its due date is never read. Null only on documents posted
    /// before the field existed: those never recorded a term, and a report ages them from their issue date rather than inventing one.
    /// </summary>
    public DateOnly? DueDate { get; private set; }

    public Guid WarehouseId { get; private set; }

    public string Currency { get; private set; }

    public decimal NetAmount { get; private set; }

    public decimal VatAmount { get; private set; }

    public decimal GrossAmount { get; private set; }

    /// <summary>
    /// Whether the company was a VAT payer for this document (GH #89): the status on the issue date when the draft was last saved, or
    /// on a credit note the one of the invoice it corrects. A document of a non-payer carries no VAT; the database refuses one that does.
    /// </summary>
    public bool IsVatPayer { get; private set; }

    /// <summary>The cost of the goods this document moved; positive, and copied into the event the ledger posts from.</summary>
    public decimal CostAmount { get; private set; }

    /// <summary>The net of the lines whose VAT rate is exempt, fixed at posting (Q14); null before posting.</summary>
    public decimal? ExemptAmount { get; private set; }

    /// <summary>Why the exempt lines are exempt (Q14, PL art. 106e ust. 1 pkt 19): typed on the draft, required at posting.</summary>
    [NotPersonalData("a legal exemption basis, not a person")]
    public string? ExemptionBasis { get; private set; }

    /// <summary>How long the document must be kept (Q19). Set at posting from the country's period, never changed afterwards.</summary>
    public DateOnly? RetentionUntil { get; private set; }

    /// <summary>
    /// Free text about the document: editable while draft, copied from the order, frozen at posting like every other column.
    /// Never printed or emailed.
    /// </summary>
    [PersonalData]
    public string? Comment { get; private set; }

    /// <summary>
    /// The price list the prices were filled from, copied from the order. It names the list only: the prices on the lines stay
    /// what they are when the list changes. Null when none was chosen, and on a credit note, whose prices come from its invoice.
    /// </summary>
    public Guid? PriceListId { get; private set; }

    /// <summary>The user who created the document, taken from the session; null on documents created before it was recorded.</summary>
    public Guid? CreatedBy { get; private set; }

    /// <summary>
    /// The employee who did the work (a seller on an invoice, the one who took the goods back on a credit note), chosen at posting. Null
    /// on a draft and on documents posted before employees existed; nothing is back-filled.
    /// </summary>
    public Guid? EmployeeId { get; private set; }

    /// <summary>The employee's name as it was at posting: a rename or a deactivation later never changes it. Personal data.</summary>
    [PersonalData]
    public string? EmployeeName { get; private set; }

    [PersonalData]
    public string? BuyerName { get; private set; }

    [PersonalData]
    public string? BuyerTaxId { get; private set; }

    /// <summary>The buyer's address at posting: the only recipient a sent document may use. Personal data, blanked by the audit trail.</summary>
    [PersonalData]
    public string? BuyerEmail { get; private set; }

    [PersonalData]
    public string? BuyerAddress { get; private set; }

    [PersonalData]
    public string? SellerName { get; private set; }

    [PersonalData]
    public string? SellerTaxId { get; private set; }

    [PersonalData]
    public string? SellerAddress { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public string Custom { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When the draft's lines were last saved; neither a deletion mark nor the posting moves it.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// The draft is marked for deletion ("Silinməyə işarəli"): it stays in the journal, still editable, but cannot be posted until it
    /// is unmarked. Only a draft is ever marked; a CHECK on the table refuses a posted row that carries the mark.
    /// </summary>
    public bool DeletionMarked { get; private set; }

    public bool IsDraft => Status == InvoiceStatus.Draft;

    public static Result<Invoice> CreateDraft(
        TenantId tenantId,
        InvoiceKind kind,
        Guid customerId,
        DateOnly issueDate,
        DateOnly? saleDate,
        Guid warehouseId,
        Currency currency,
        Guid? correctsInvoiceId = null,
        SalesOrderId? orderId = null,
        CreditKind? creditKind = null,
        Guid? createdBy = null,
        string? comment = null,
        Guid? priceListId = null,
        bool isVatPayer = true)
    {
        if (customerId == Guid.Empty)
        {
            return Fail("sales.customer_invalid", "An invoice names its customer.");
        }

        if (warehouseId == Guid.Empty)
        {
            return Fail("sales.warehouse_invalid", "An invoice names the warehouse its goods leave from.");
        }

        if (kind == InvoiceKind.CreditNote && correctsInvoiceId is null)
        {
            return Fail("sales.credit_note_invalid", "A credit note names the invoice it corrects.");
        }

        return Result.Success(new Invoice
        {
            Id = InvoiceId.New(),
            TenantId = tenantId,
            Kind = kind,
            Status = InvoiceStatus.Draft,
            CorrectsInvoiceId = correctsInvoiceId is { } corrected ? new InvoiceId(corrected) : null,
            CreditKind = kind == InvoiceKind.CreditNote ? creditKind ?? Domain.CreditKind.Return : null,
            OrderId = orderId,
            CustomerId = customerId,
            IssueDate = issueDate,
            SaleDate = saleDate ?? issueDate,
            DueDate = issueDate.AddDays(DefaultTermDays),
            WarehouseId = warehouseId,
            Currency = currency.Code,
            Comment = DocumentComment.Normalize(comment),
            CreatedBy = createdBy,
            PriceListId = priceListId,
            IsVatPayer = isVatPayer,
            Version = 1,
        });
    }

    /// <summary>Replaces the totals a draft edit produced; the lines themselves are rows the service writes.</summary>
    public Result SetTotals(InvoiceTotals totals)
    {
        ArgumentNullException.ThrowIfNull(totals);
        if (!IsDraft)
        {
            return Fail("sales.invoice_posted", "A posted invoice never changes; correct it with a credit note.");
        }

        NetAmount = totals.Net;
        VatAmount = totals.Vat;
        GrossAmount = totals.Gross;
        Version++;
        return Result.Success();
    }

    /// <summary>The VAT status a draft edit was priced under. It does not move the version: the edit's other setters do.</summary>
    public Result SetVatStatus(bool isVatPayer)
    {
        if (!IsDraft)
        {
            return Fail("sales.invoice_posted", "A posted invoice never changes; correct it with a credit note.");
        }

        IsVatPayer = isVatPayer;
        return Result.Success();
    }

    /// <summary>
    /// Moves the dates of a draft. Without a sale date the sale date follows the issue date, which is what makes the common case
    /// (the supply happened when the invoice was issued) one field on the wire. Without a due date it is the issue date plus
    /// <paramref name="termDays"/>, the company's payment term, or <see cref="DefaultTermDays"/> when the company set none.
    /// </summary>
    public Result SetDates(DateOnly issueDate, DateOnly? saleDate, DateOnly? dueDate, int? termDays)
    {
        if (!IsDraft)
        {
            return Fail("sales.invoice_posted", "A posted invoice never changes; correct it with a credit note.");
        }

        var due = dueDate ?? issueDate.AddDays(termDays ?? DefaultTermDays);
        if (due < issueDate)
        {
            return Fail("sales.due_date_invalid", "A due date is not before the issue date.");
        }

        IssueDate = issueDate;
        SaleDate = saleDate ?? issueDate;
        DueDate = due;
        Version++;
        return Result.Success();
    }

    /// <summary>Moves the customer and the warehouse of a draft; a posted document keeps both.</summary>
    public Result SetParties(Guid customerId, Guid warehouseId)
    {
        if (!IsDraft)
        {
            return Fail("sales.invoice_posted", "A posted invoice never changes; correct it with a credit note.");
        }

        CustomerId = customerId;
        WarehouseId = warehouseId;
        Version++;
        return Result.Success();
    }

    /// <summary>
    /// The free-text comment of a draft. It does not move the version on its own: it is set within a draft edit whose
    /// other setters already do.
    /// </summary>
    public Result SetComment(string? comment)
    {
        // Part of a draft edit whose other setters move the version; a posted document refuses here and in the database trigger.
        if (!IsDraft)
        {
            return Fail("sales.invoice_posted", "A posted invoice never changes; correct it with a credit note.");
        }

        Comment = DocumentComment.Normalize(comment);
        return Result.Success();
    }

    /// <summary>The draft's lines are saved now, at the prices they carry.</summary>
    public void LinesSaved(DateTimeOffset now) => UpdatedAt = now;

    /// <summary>The price list of a draft. Like the comment, it is set within a draft edit whose other setters move the version.</summary>
    public Result SetPriceList(Guid? priceListId)
    {
        if (!IsDraft)
        {
            return Fail("sales.invoice_posted", "A posted invoice never changes; correct it with a credit note.");
        }

        PriceListId = priceListId;
        return Result.Success();
    }

    /// <summary>
    /// Why the exempt lines carry no VAT. Any draft may state it; posting refuses an exempt document without it, and posting a
    /// document with no exempt line clears it, so a later reader cannot see a reason that does not apply.
    /// </summary>
    public Result SetExemptionBasis(string? basis)
    {
        if (!IsDraft)
        {
            return Fail("sales.invoice_posted", "A posted document never changes; correct it with a credit note.");
        }

        ExemptionBasis = string.IsNullOrWhiteSpace(basis) ? null : basis.Trim();
        Version++;
        return Result.Success();
    }

    /// <summary>
    /// Marks or unmarks the draft for deletion. Repeating either is harmless: a draft already in the asked state is left untouched,
    /// version included. A posted document is never marked, because it is never deleted either.
    /// </summary>
    public Result SetDeletionMark(bool marked)
    {
        if (!IsDraft)
        {
            return Fail("sales.invoice_posted", "A posted document is never marked for deletion; correct it with a credit note.");
        }

        if (DeletionMarked != marked)
        {
            DeletionMarked = marked;
            Version++;
        }

        return Result.Success();
    }

    /// <summary>Takes the number, the snapshots and the cost the posting produced; the only way out of <see cref="InvoiceStatus.Draft"/>.</summary>
    public Result Post(
        string number,
        InvoiceSnapshots snapshots,
        decimal costAmount,
        decimal exemptAmount,
        DateOnly? retentionUntil,
        DateTimeOffset now,
        Guid employeeId,
        string employeeName)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        ArgumentException.ThrowIfNullOrWhiteSpace(employeeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        if (!IsDraft)
        {
            return Fail("sales.invoice_posted", "The invoice is already posted.");
        }

        Number = number;
        Status = InvoiceStatus.Posted;
        PostedAt = now;
        CostAmount = costAmount;
        ExemptAmount = exemptAmount;
        RetentionUntil = retentionUntil;
        EmployeeId = employeeId;
        EmployeeName = employeeName;
        BuyerName = snapshots.BuyerName;
        BuyerTaxId = snapshots.BuyerTaxId;
        BuyerEmail = snapshots.BuyerEmail;
        BuyerAddress = snapshots.BuyerAddress;
        SellerName = snapshots.SellerName;
        SellerTaxId = snapshots.SellerTaxId;
        SellerAddress = snapshots.SellerAddress;
        Version++;
        return Result.Success();
    }

    private static Result<Invoice> Fail(string code, string message) => Result.Failure<Invoice>(new Error(code, message));
}

/// <summary>
/// The buyer and seller as they were at posting, so the document reproduces itself even after the party or the company profile
/// changed. The addresses are JSON text; the domain never parses them.
/// </summary>
internal sealed record InvoiceSnapshots(
    string? BuyerName,
    string? BuyerTaxId,
    string? BuyerEmail,
    string? BuyerAddress,
    string? SellerName,
    string? SellerTaxId,
    string? SellerAddress);

/// <summary>One line of an invoice: what was sold, at which price and rate, and the money the calculator derived.</summary>
internal sealed class InvoiceLine : ITenantOwned
{
    private InvoiceLine()
    {
        ProductName = string.Empty;
        ProductKind = string.Empty;
        UnitCode = string.Empty;
        VatRateCode = string.Empty;
    }

    public InvoiceLineId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public InvoiceId InvoiceId { get; private set; }

    public int LineNo { get; private set; }

    public Guid ProductId { get; private set; }

    public string ProductName { get; private set; }

    /// <summary>The value of the product's characteristic sold on this line (plan 58 part B: a series, say); one line is one value.</summary>
    public Guid? CharacteristicId { get; private set; }

    /// <summary>That value's text as it was when the draft was last saved, or when it posted: a later rename never changes it.</summary>
    [NotPersonalData("a product's batch or series, not a person")]
    public string? CharacteristicText { get; private set; }

    public string ProductKind { get; private set; }

    public string UnitCode { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal DiscountPercent { get; private set; }

    public string VatRateCode { get; private set; }

    public decimal VatPercent { get; private set; }

    /// <summary>
    /// What the line's VAT rate meant when it was priced: taxable, exempt or outside the scope of the tax. Snapshotted with the
    /// rest of the line's VAT facts, so a later rate-table change never reinterprets a posted document.
    /// </summary>
    public VatCategory VatCategory { get; private set; }

    public decimal NetAmount { get; private set; }

    public decimal VatAmount { get; private set; }

    public decimal GrossAmount { get; private set; }

    /// <summary>The moving average unit cost of a goods line at posting; null on a service line and before posting.</summary>
    public decimal? UnitCost { get; private set; }

    /// <summary>On a credit note line, the invoice line it corrects.</summary>
    public InvoiceLineId? CorrectsLineId { get; private set; }

    /// <summary>
    /// On a price-change credit note line, the unit price the corrected line has from now on; <see cref="UnitPrice"/> is the price it
    /// had before and <see cref="Quantity"/> what was still on the line. Null on every other line.
    /// </summary>
    public decimal? NewUnitPrice { get; private set; }

    /// <summary>Takes the value's text as it is when the draft posts.</summary>
    public void NameCharacteristic(string text) => CharacteristicText = text;

    public static InvoiceLine Create(TenantId tenantId, InvoiceId invoiceId, int lineNo, LineDraft draft) =>
        new()
        {
            Id = InvoiceLineId.New(),
            TenantId = tenantId,
            InvoiceId = invoiceId,
            LineNo = lineNo,
            ProductId = draft.ProductId,
            ProductName = draft.ProductName,
            CharacteristicId = draft.CharacteristicId,
            CharacteristicText = draft.CharacteristicText,
            ProductKind = draft.ProductKind,
            UnitCode = draft.UnitCode,
            Quantity = draft.Quantity,
            UnitPrice = draft.UnitPrice,
            DiscountPercent = draft.DiscountPercent,
            VatRateCode = draft.VatRateCode,
            VatPercent = draft.VatPercent,
            VatCategory = draft.VatCategory,
            NetAmount = draft.Net,
            VatAmount = draft.Vat,
            GrossAmount = draft.Gross,
            CorrectsLineId = draft.CorrectsLineId,
            NewUnitPrice = draft.NewUnitPrice,
            PriceDocumentId = draft.PriceDocumentId,
            PriceHeldByDeposit = draft.PriceHeldByDeposit,
        };

    /// <summary>
    /// The price document whose price this line took (GH #775): set when the line is saved with a price list whose price in force it
    /// equals, and cleared at posting when that document is no longer posted. Server-only; no view or body carries it.
    /// </summary>
    public Guid? PriceDocumentId { get; private set; }

    /// <summary>
    /// Only the money taken on the order let its member save this line at the order's price (decision 85): it was below their lowest price.
    /// Posting asks the price again when that money was given back since. Server-only; no view or body carries it.
    /// </summary>
    public bool PriceHeldByDeposit { get; private set; }

    /// <summary>Forgets the mark: the line keeps its price, and nothing depends on the document any more.</summary>
    public void ClearPriceDocument() => PriceDocumentId = null;

    /// <summary>Records the cost the stock posting reported for this line; only a goods line has one.</summary>
    public void SetUnitCost(decimal? unitCost) => UnitCost = unitCost;

    /// <summary>The money a credit note's line carries: the difference the invoice produced (Q15-A). Posting writes it.</summary>
    public void SetAmounts(decimal net, decimal vat, decimal gross)
    {
        NetAmount = net;
        VatAmount = vat;
        GrossAmount = gross;
    }
}

/// <summary>One line as the service builds it, before it becomes a row: the product facts and the calculator's money.</summary>
internal sealed record LineDraft(
    Guid ProductId,
    string ProductName,
    string ProductKind,
    string UnitCode,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    string VatRateCode,
    decimal VatPercent,
    VatCategory VatCategory,
    decimal Net,
    decimal Vat,
    decimal Gross,
    InvoiceLineId? CorrectsLineId = null,
    decimal? NewUnitPrice = null,
    Guid? PriceDocumentId = null,
    Guid? CharacteristicId = null,
    string? CharacteristicText = null,
    bool PriceHeldByDeposit = false);
