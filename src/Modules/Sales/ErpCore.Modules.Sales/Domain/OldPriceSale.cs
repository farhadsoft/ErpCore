using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Domain;

/// <summary>
/// One posted invoice line that sold goods at an order's older price, below the lowest price its invoice's creator could give that day, or
/// let through only by the order's money (decision 85). Posting writes it in its own transaction, and nothing changes or deletes it (<c>TablePrivileges.AppendOnly</c> and
/// <c>RlsSql.PreventMutation</c>): a deposit of any size keeps an order's prices, and this list is the control of that.
/// </summary>
internal sealed class OldPriceSale : ITenantOwned
{
    private OldPriceSale()
    {
    }

    public OldPriceSaleId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public SalesOrderId OrderId { get; private set; }

    public InvoiceId InvoiceId { get; private set; }

    /// <summary>The line's number on the invoice.</summary>
    public int LineNo { get; private set; }

    /// <summary>The invoice's issue date.</summary>
    public DateOnly SoldOn { get; private set; }

    public Guid WarehouseId { get; private set; }

    public Guid ProductId { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal DiscountPercent { get; private set; }

    /// <summary>
    /// The lowest price the invoice's creator could give on the day of posting, or the member who posted when the creator could give this
    /// one; null when no price list had the product.
    /// </summary>
    public decimal? LowestPrice { get; private set; }

    /// <summary>
    /// All the money taken on the order less what was given back, also what its earlier invoices used. The audit log hides it: its readers need not be allowed to
    /// read payments.
    /// </summary>
    [Sensitive]
    public decimal Deposit { get; private set; }

    /// <summary>The invoice's creator; null on an invoice that names none.</summary>
    public Guid? CreatedBy { get; private set; }

    public Guid PostedBy { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    public static OldPriceSale Create(
        SalesOrderId orderId,
        Invoice invoice,
        InvoiceLine line,
        decimal? lowestPrice,
        decimal deposit,
        Guid postedBy,
        DateTimeOffset recordedAt) =>
        new()
        {
            Id = OldPriceSaleId.New(),
            TenantId = invoice.TenantId,
            OrderId = orderId,
            InvoiceId = invoice.Id,
            LineNo = line.LineNo,
            SoldOn = invoice.IssueDate,
            WarehouseId = invoice.WarehouseId,
            ProductId = line.ProductId,
            Quantity = line.Quantity,
            UnitPrice = line.UnitPrice,
            DiscountPercent = line.DiscountPercent,
            LowestPrice = lowestPrice,
            Deposit = deposit,
            CreatedBy = invoice.CreatedBy,
            PostedBy = postedBy,
            RecordedAt = recordedAt,
        };
}
