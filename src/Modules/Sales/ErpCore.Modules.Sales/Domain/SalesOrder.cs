using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Sales.Domain;

internal enum SalesOrderStatus
{
    Draft,
    Invoiced,
}

/// <summary>
/// A customer's order. It stays a draft while something on it is unsold. Invoices take all or part of its lines; when nothing is
/// left to sell it is invoiced, and it opens again if an invoice gives something back.
/// </summary>
internal sealed class SalesOrder : ITenantOwned
{
    private SalesOrder()
    {
    }

    public SalesOrderId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    /// <summary>
    /// The order's number, such as <c>SF/2026/0007</c>, taken on the transaction of its first save (GH #823). Its year is the order
    /// date's year at that moment, and it never changes afterwards.
    /// </summary>
    public string Number { get; private set; } = null!;

    public Guid CustomerId { get; private set; }

    public DateOnly OrderDate { get; private set; }

    /// <summary>
    /// The warehouse the goods are reserved in. Optional: an order without one still reserves, but only in the company's
    /// totals and on the report's "No warehouse" line.
    /// </summary>
    public Guid? WarehouseId { get; private set; }

    /// <summary>Free text about the order: editable while draft and copied to the invoice made from it.</summary>
    [PersonalData]
    public string? Comment { get; private set; }

    /// <summary>
    /// The price list the order's prices were filled from, and the one its invoice takes over. It names the list only: the typed
    /// prices stay what they are when the list changes. Null when none was chosen.
    /// </summary>
    public Guid? PriceListId { get; private set; }

    /// <summary>The user who created the order, taken from the session; null on orders created before it was recorded.</summary>
    public Guid? CreatedBy { get; private set; }

    public SalesOrderStatus Status { get; private set; }

    public InvoiceId? InvoiceId { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When the lines were last saved; a deletion mark does not move it.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>The draft order is marked for deletion: still editable, never invoiced until it is unmarked.</summary>
    public bool DeletionMarked { get; private set; }

    public bool IsDraft => Status == SalesOrderStatus.Draft;

    public static Result<SalesOrder> Create(
        TenantId tenantId,
        Guid customerId,
        DateOnly orderDate,
        DateTimeOffset now,
        Guid? warehouseId = null,
        string? comment = null,
        Guid? createdBy = null,
        Guid? priceListId = null)
    {
        if (customerId == Guid.Empty)
        {
            return Result.Failure<SalesOrder>(new Error("sales.customer_invalid", "An order names its customer."));
        }

        return Result.Success(new SalesOrder
        {
            Id = SalesOrderId.New(),
            TenantId = tenantId,
            CustomerId = customerId,
            OrderDate = orderDate,
            WarehouseId = warehouseId,
            Comment = DocumentComment.Normalize(comment),
            CreatedBy = createdBy,
            PriceListId = priceListId,
            Status = SalesOrderStatus.Draft,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        });
    }

    /// <summary>Takes the number the series gave; an order is numbered once, before it is first saved.</summary>
    public void AssignNumber(string number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        if (Number is not null)
        {
            throw new InvalidOperationException("An order is numbered once.");
        }

        Number = number;
    }

    public Result SetCustomer(
        Guid customerId,
        DateOnly orderDate,
        Guid? warehouseId = null,
        string? comment = null,
        Guid? priceListId = null)
    {
        if (!IsDraft)
        {
            return Result.Failure(new Error("sales.order_invoiced", "An invoiced order never changes."));
        }

        CustomerId = customerId;
        OrderDate = orderDate;
        WarehouseId = warehouseId;
        Comment = DocumentComment.Normalize(comment);
        PriceListId = priceListId;
        Version++;
        return Result.Success();
    }

    /// <summary>The lines are saved now, at the prices they carry.</summary>
    public void LinesSaved(DateTimeOffset now) => UpdatedAt = now;

    /// <summary>Marks or unmarks the draft order for deletion; repeating either leaves the order untouched, version included.</summary>
    public Result SetDeletionMark(bool marked)
    {
        if (!IsDraft)
        {
            return Result.Failure(new Error("sales.order_invoiced", "An invoiced order is never marked for deletion."));
        }

        if (DeletionMarked != marked)
        {
            DeletionMarked = marked;
            Version++;
        }

        return Result.Success();
    }

    /// <summary>
    /// Takes what the order's live invoices say after one of them was made, edited, marked or unmarked: invoiced when nothing is
    /// left to sell, open again when something is. <paramref name="firstInvoice"/> is the oldest of them. The version moves every
    /// time, because a screen read before this shows another quantity left to sell.
    /// </summary>
    public void Recalculate(bool everythingSold, InvoiceId? firstInvoice)
    {
        // A marked order is never "invoiced": the table refuses both at once.
        var status = everythingSold && !DeletionMarked ? SalesOrderStatus.Invoiced : SalesOrderStatus.Draft;
        Status = status;
        InvoiceId = firstInvoice;
        Version++;
    }
}

/// <summary>One line of an order: what the customer asked for, before it becomes an invoice line.</summary>
internal sealed class SalesOrderLine : ITenantOwned
{
    private SalesOrderLine()
    {
    }

    public SalesOrderLineId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public SalesOrderId OrderId { get; private set; }

    public int LineNo { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>The value of the product's characteristic the customer asked for (plan 58 part B: a series, say).</summary>
    public Guid? CharacteristicId { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal DiscountPercent { get; private set; }

    /// <summary>The price document whose price this line took (GH #775); server-only, handed on to the invoice line.</summary>
    public Guid? PriceDocumentId { get; private set; }

    public static SalesOrderLine Create(TenantId tenantId, SalesOrderId orderId, int lineNo, OrderLineDraft draft) =>
        new()
        {
            Id = SalesOrderLineId.New(),
            TenantId = tenantId,
            OrderId = orderId,
            LineNo = lineNo,
            ProductId = draft.ProductId,
            Quantity = draft.Quantity,
            UnitPrice = draft.UnitPrice,
            DiscountPercent = draft.DiscountPercent,
            PriceDocumentId = draft.PriceDocumentId,
            CharacteristicId = draft.CharacteristicId,
        };
}

/// <summary>One order line as it arrives: no money is computed for an order, only for the invoice it becomes.</summary>
internal sealed record OrderLineDraft(Guid ProductId, decimal Quantity, decimal UnitPrice, decimal DiscountPercent, Guid? PriceDocumentId = null, Guid? CharacteristicId = null);
