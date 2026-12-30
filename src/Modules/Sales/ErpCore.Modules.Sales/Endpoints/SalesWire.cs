using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Endpoints;

/// <summary>
/// The sales wire: every amount and every quantity is a decimal string in a request and in a response, so a JSON number never loses
/// the last digits on the way through <c>double</c>. Dates are <c>yyyy-MM-dd</c>. A number in a money field is the error
/// <c>sales.amount_format</c> -- the field is bound as a <see cref="JsonElement"/> so the refusal names the field instead of failing
/// the deserializer.
/// </summary>
internal static class SalesWire
{
    public static Error? Amount(JsonElement? element, string what, string field, out decimal value)
    {
        value = 0m;
        if (element is not { } text || text.ValueKind == JsonValueKind.Null)
        {
            return Fail($"A {what} is a decimal string.", field);
        }

        if (text.ValueKind != JsonValueKind.String)
        {
            return Format(field, $"A {what} is a decimal string.");
        }

        return DecimalText.TryParse(text.GetString(), out value)
            ? null
            : Format(field, $"A {what} is a decimal string.");
    }

    /// <summary>
    /// The payment of a post body, or null without one. The method is judged here, before the posting compares the amount: a method that is
    /// always refused would otherwise let a caller who may not read payments try out amounts.
    /// </summary>
    public static Error? Payment(PostPaymentBody? body, out InvoicePaymentInput? payment)
    {
        payment = null;
        if (body is null)
        {
            return null;
        }

        var invalid = Amount(body.Amount, "payment amount", "/payment/amount", out var amount)
            ?? (decimal.Round(amount, 2) == amount
                ? null
                : Format("/payment/amount", $"The payment amount is {body.Amount!.Value.GetString()}, with more than two decimals. Enter it with at most two."));
        if (body.Method is null || !PaymentMethods.All.Contains(body.Method))
        {
            invalid = With(invalid, MethodInvalid);
        }

        DateOnly? date = null;
        if (body.Date is not null)
        {
            if (Date(body.Date, "payment date", "/payment/date", out var sent) is { } undated)
            {
                invalid = With(invalid, undated);
            }

            date = sent;
        }

        if (invalid is not null)
        {
            return invalid;
        }

        payment = new InvoicePaymentInput(body.Method!, amount, date);
        return null;

        static Error With(Error? first, Error second) => first is null ? second : RefusalMerge.Together(first, second);
    }

    private static readonly string MethodMessage = $"The payment method is not one of: {string.Join(", ", PaymentMethods.All)}. Choose one of them.";

    /// <summary>The code Payments gives the same fault.</summary>
    private static readonly Error MethodInvalid = new(
        "payments.method_invalid",
        MethodMessage,
        new Dictionary<string, IReadOnlyList<string>> { ["/payment/method"] = [MethodMessage] });

    /// <summary>True when the field is present and not JSON null; an absent optional amount is not an error.</summary>
    public static bool Present(JsonElement? element) => element is { ValueKind: not JsonValueKind.Null };

    private static Error Format(string field, string message) =>
        new("sales.amount_format", message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    public static Error? Date(string? text, string what, string field, out DateOnly value)
    {
        if (text is not null && DateOnly.TryParseExact(
                text,
                "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out value))
        {
            return null;
        }

        value = default;
        return Fail($"A {what} is a date (yyyy-MM-dd).", field);
    }

    public static Error Fail(string message, string field) =>
        new("sales.request_invalid", message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    public static InvoicePreviewResponse Preview(InvoicePreview preview) =>
        new(
            preview.Currency,
            DecimalText.Amount(preview.Totals.Net),
            DecimalText.Amount(preview.Totals.Vat),
            DecimalText.Amount(preview.Totals.Gross),
            [.. preview.Lines.Select((line, index) => new PreviewLineResponse(
                index + 1,
                line.ProductId,
                line.VatRateCode,
                DecimalText.Format(line.VatPercent),
                line.VatCategory.ToString(),
                DecimalText.Amount(line.Net),
                DecimalText.Amount(line.Vat),
                DecimalText.Amount(line.Gross)))],
            [.. preview.Totals.RateTotals.Select(rate => new PreviewRateResponse(
                rate.Category.ToString(),
                rate.RateCode,
                DecimalText.Amount(rate.Net),
                DecimalText.Amount(rate.Vat),
                DecimalText.Amount(rate.Net + rate.Vat)))],
            preview.IsVatPayer);

    public static InvoiceResponse Response(InvoiceView invoice, CallerSees sees) =>
        new(
            invoice.Id,
            invoice.Kind,
            invoice.Status,
            invoice.Number,
            invoice.CorrectsInvoiceId,
            invoice.OrderId,
            invoice.CustomerId,
            invoice.IssueDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            invoice.SaleDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            invoice.DueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            invoice.WarehouseId,
            invoice.Currency,
            DecimalText.Amount(invoice.Net),
            DecimalText.Amount(invoice.Vat),
            DecimalText.Amount(invoice.Gross),
            sees.Costs ? DecimalText.Amount(invoice.Cost) : null,
            DecimalText.Amount(invoice.ExemptAmount ?? 0m),
            invoice.ExemptionBasis,
            invoice.RetentionUntil?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            invoice.BuyerName,
            invoice.BuyerTaxId,
            invoice.BuyerAddress,
            invoice.SellerName,
            invoice.SellerTaxId,
            invoice.SellerAddress,
            invoice.PostedAt,
            [.. invoice.Lines.Select(line => new InvoiceLineResponse(
                line.Id,
                line.LineNo,
                line.ProductId,
                line.ProductName,
                line.ProductKind,
                line.UnitCode,
                DecimalText.Format(line.Quantity),
                DecimalText.Format(line.UnitPrice),
                DecimalText.Format(line.DiscountPercent),
                line.VatRateCode,
                DecimalText.Format(line.VatPercent),
                DecimalText.Amount(line.Net),
                DecimalText.Amount(line.Vat),
                DecimalText.Amount(line.Gross),
                sees.Costs && line.UnitCost is { } unitCost ? DecimalText.Format(unitCost) : null,
                line.NewUnitPrice is { } newUnitPrice ? DecimalText.Format(newUnitPrice) : null,
                line.CreditableQuantity is { } creditable ? DecimalText.Format(creditable) : null,
                line.CurrentUnitPrice is { } current ? DecimalText.Format(current) : null,
                line.CharacteristicId,
                line.Characteristic))],
            invoice.Version,
            invoice.CustomerName,
            invoice.MarkedForDeletion,
            invoice.CreditKind,
            invoice.Comment,
            invoice.CreatedBy,
            invoice.PriceListId,
            invoice.PriceListName,
            invoice.EmployeeId,
            invoice.EmployeeName,
            invoice.OrderNumber,
            invoice.IsVatPayer,
            sees.Payments && invoice.AdvanceToApply is { } advance ? DecimalText.Amount(advance) : null,
            sees.Payments && invoice.AdvanceToApply is { } used ? DecimalText.Amount(invoice.Gross - used) : null);

    public static object Response(InvoiceAvailabilityView view) => new
    {
        invoiceId = view.InvoiceId,
        warehouseId = view.WarehouseId,
        @short = view.Short,
        lines = view.Lines.Select(line => new
        {
            productId = line.ProductId,
            productName = line.ProductName,
            requested = DecimalText.Format(line.Requested),
            onHand = DecimalText.Format(line.OnHand),
            reservedByOthers = DecimalText.Format(line.ReservedByOthers),
            free = DecimalText.Format(line.Free),
            @short = line.Short,
            characteristicId = line.CharacteristicId,
            characteristic = line.Characteristic,
        }),
    };

    public static TransferableOrderResponse Response(TransferableOrderView order) =>
        new(
            order.Id,
            order.Number,
            order.WarehouseId,
            order.OrderDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            [.. order.Lines.Select(ToSendLine)]);

    private static TransferableLineResponse ToSendLine(TransferableLineView line) => new(
        line.ProductId,
        line.ProductName,
        line.CharacteristicId,
        line.Characteristic,
        DecimalText.Format(line.Quantity),
        DecimalText.Format(line.Moved),
        DecimalText.Format(line.InTransit),
        DecimalText.Format(line.LeftToSend));

    public static OrderResponse Response(OrderView order) => Response(order, default);

    public static OrderResponse Response(OrderView order, CallerSees sees) =>
        new(
            order.Id,
            order.CustomerId,
            order.OrderDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            order.Status,
            order.InvoiceId,
            [.. order.Lines.Select(line => new OrderLineResponse(
                line.Id,
                line.LineNo,
                line.ProductId,
                DecimalText.Format(line.Quantity),
                DecimalText.Format(line.UnitPrice),
                DecimalText.Format(line.DiscountPercent),
                line.ProductName,
                line.UnitCode,
                line.OpenQuantity is { } open ? DecimalText.Format(open) : null,
                line.CharacteristicId,
                line.Characteristic,
                line.TodayPrice is { } today ? DecimalText.Format(today) : null))],
            order.Version,
            order.CustomerName,
            order.MarkedForDeletion,
            order.WarehouseId,
            order.Comment,
            order.CreatedBy,
            order.PriceListId,
            order.PriceListName,
            order.Number,
            order.InvoiceNumber,
            [.. (order.Invoices ?? []).Select(invoice => new OrderInvoiceResponse(
                invoice.Id,
                invoice.Number,
                invoice.Status,
                invoice.IssueDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                invoice.WarehouseId,
                invoice.MarkedForDeletion))],
            [.. (order.Transfers ?? []).Select(transfer => new OrderTransferResponse(
                transfer.DocumentId,
                transfer.Number,
                transfer.DocumentDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                transfer.OnTheWay))],
            order.Sold,
            order.Moved,
            sees.Payments && order.Paid is { } paid
                ? new OrderPaidResponse(paid.State, DecimalText.Amount(paid.Amount), DecimalText.Amount(paid.Total))
                : null,
            order.ToSend is { } goods ? [.. goods.Select(ToSendLine)] : null);

    public static object Response(PriceListInfo list) => new
    {
        id = list.Id,
        name = list.Name,
        isDefault = list.IsDefault,
        currency = list.Currency,
    };

    public static object Response(SellingRule selling) => new
    {
        rule = selling.Rule switch
        {
            PriceRule.List => "list",
            PriceRule.Limit => "limit",
            _ => "free",
        },
        priceListId = selling.PriceListId,
    };

    public static object Response(PriceLookup lookup) => new
    {
        currency = lookup.Currency,
        vatPayer = lookup.VatPayer,
        prices = lookup.Prices.Select(price => new
        {
            productId = price.Key,
            // Written as the catalog writes the same price: "10", not "10.0000".
            unitPrice = price.Value.UnitPrice.ToString("0.####", CultureInfo.InvariantCulture),
            validFrom = price.Value.ValidFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            priceWithVat = lookup.WithVat is not null && lookup.WithVat.TryGetValue(price.Key, out var withVat)
                ? withVat.ToString("0.####", CultureInfo.InvariantCulture)
                : null,
        }),
        limited = lookup.Lowest is not null,
        lowestPrices = (lookup.Lowest ?? new Dictionary<Guid, decimal>()).Select(price => new
        {
            productId = price.Key,
            lowestPrice = price.Value.ToString("0.####", CultureInfo.InvariantCulture),
        }),
    };
}

/// <summary>
/// An order as it arrives; <c>WarehouseId</c>, <c>Comment</c> and <c>PriceListId</c> are optional, and a PUT that leaves one out
/// clears it (the body replaces the order).
/// </summary>
internal sealed record OrderBody(
    Guid CustomerId,
    string? OrderDate,
    IReadOnlyList<OrderLineBody>? Lines,
    int? Version = null,
    Guid? WarehouseId = null,
    string? Comment = null,
    Guid? PriceListId = null);

internal sealed record OrderLineBody(
    Guid ProductId,
    JsonElement? Quantity,
    JsonElement? UnitPrice,
    JsonElement? DiscountPercent,
    Guid? CharacteristicId = null);

/// <summary>
/// The optional body of a post: the employee who did the work (without one the signed-in user's own employee is stamped), and the
/// version of the draft the caller saw. A draft changed since that version is not posted; without a version nothing is compared.
/// <c>Payment</c> is what the retail buyer of a shop pays at the counter; no other document takes one.
/// </summary>
internal sealed record PostBody(Guid? EmployeeId, int? Version = null, PostPaymentBody? Payment = null);

/// <summary>The money goes into the till of the invoice's shop, so the body names none. Without <c>Date</c> it came in today.</summary>
internal sealed record PostPaymentBody(string? Method, JsonElement? Amount, string? Date = null);

/// <summary>
/// A sale from an order: without <c>WarehouseId</c> the invoice takes the order's warehouse, and without <c>Lines</c> everything
/// still open on the order. <c>Version</c> is the order's, as the caller saw it: an order changed since is not sold from; without a
/// version nothing is compared.
/// </summary>
internal sealed record InvoiceOrderBody(
    string? IssueDate,
    string? SaleDate,
    Guid? WarehouseId = null,
    int? Version = null,
    IReadOnlyList<SellLineBody>? Lines = null);

internal sealed record SellLineBody(
    Guid OrderLineId,
    JsonElement? Quantity,
    JsonElement? UnitPrice = null,
    JsonElement? DiscountPercent = null,
    Guid? CharacteristicId = null,
    bool? UseTodayPrice = null);

/// <summary>Goods of an order sent from <c>FromWarehouseId</c> to the order's warehouse; the target is never named here.</summary>
internal sealed record OrderTransferBody(Guid FromWarehouseId, IReadOnlyList<SendLineBody?>? Lines);

internal sealed record SendLineBody(Guid ProductId, JsonElement? Quantity, Guid? CharacteristicId = null);

/// <summary>The money of an invoice body that was priced but not saved; every amount is a decimal string.</summary>
internal sealed record InvoicePreviewResponse(
    string Currency,
    string Net,
    string Vat,
    string Gross,
    IReadOnlyList<PreviewLineResponse> Lines,
    IReadOnlyList<PreviewRateResponse> Rates,
    bool IsVatPayer);

internal sealed record PreviewLineResponse(
    int LineNo,
    Guid ProductId,
    string VatRateCode,
    string VatPercent,
    string Category,
    string Net,
    string Vat,
    string Gross);

internal sealed record PreviewRateResponse(string Category, string RateCode, string Net, string Vat, string Gross);

internal sealed record InvoiceBody(
    Guid CustomerId,
    string? IssueDate,
    string? SaleDate,
    Guid WarehouseId,
    IReadOnlyList<InvoiceLineBody>? Lines,
    string? ExemptionBasis,
    string? DueDate,
    int? Version = null,
    string? Comment = null,
    Guid? PriceListId = null);

internal sealed record InvoiceLineBody(
    Guid ProductId,
    JsonElement? Quantity,
    JsonElement? UnitPrice,
    JsonElement? DiscountPercent,
    Guid? CharacteristicId = null);

/// <summary>A credit note request: <c>kind</c> is <c>return</c> (the default) or <c>price</c>.</summary>
internal sealed record CreditNoteBody(string? IssueDate, IReadOnlyList<CreditLineBody>? Lines, string? Kind = null);

/// <summary>
/// A return line names a quantity; a price-change line names the new unit price, and its quantity is what is left. Neither names a
/// series: it is the invoice line's, and one sent here is refused.
/// </summary>
internal sealed record CreditLineBody(
    Guid InvoiceLineId, JsonElement? Quantity, JsonElement? NewUnitPrice = null, Guid? CharacteristicId = null);

internal sealed record OrderResponse(
    Guid Id,
    Guid CustomerId,
    string OrderDate,
    string Status,
    Guid? InvoiceId,
    IReadOnlyList<OrderLineResponse> Lines,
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
    IReadOnlyList<OrderInvoiceResponse>? Invoices = null,
    IReadOnlyList<OrderTransferResponse>? Transfers = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sold = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Moved = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OrderPaidResponse? Paid = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TransferableLineResponse>? ToSend = null);

internal sealed record OrderPaidResponse(string State, string Amount, string Total);

internal sealed record OrderInvoiceResponse(
    Guid Id,
    string? Number,
    string Status,
    string IssueDate,
    Guid WarehouseId,
    bool MarkedForDeletion);

internal sealed record OrderTransferResponse(Guid DocumentId, string Number, string DocumentDate, bool OnTheWay);

internal sealed record TransferableOrderResponse(
    Guid Id,
    string Number,
    Guid WarehouseId,
    string OrderDate,
    IReadOnlyList<TransferableLineResponse> Lines);

internal sealed record TransferableLineResponse(
    Guid ProductId,
    string ProductName,
    Guid? CharacteristicId,
    string? Characteristic,
    string Quantity,
    string Moved,
    string InTransit,
    string LeftToSend);

internal sealed record OrderLineResponse(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string Quantity,
    string UnitPrice,
    string DiscountPercent,
    string? ProductName = null,
    string? UnitCode = null,
    string? OpenQuantity = null,
    Guid? CharacteristicId = null,
    string? Characteristic = null,
    string? TodayPrice = null);

internal sealed record InvoiceResponse(
    Guid Id,
    string Kind,
    string Status,
    string? Number,
    Guid? CorrectsInvoiceId,
    Guid? OrderId,
    Guid CustomerId,
    string IssueDate,
    string SaleDate,
    string? DueDate,
    Guid WarehouseId,
    string Currency,
    string Net,
    string Vat,
    string Gross,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Cost,
    string ExemptAmount,
    string? ExemptionBasis,
    string? RetentionUntil,
    string? BuyerName,
    string? BuyerTaxId,
    string? BuyerAddress,
    string? SellerName,
    string? SellerTaxId,
    string? SellerAddress,
    DateTimeOffset? PostedAt,
    IReadOnlyList<InvoiceLineResponse> Lines,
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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AdvanceToApply = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ToPay = null);

internal sealed record InvoiceLineResponse(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string ProductName,
    string ProductKind,
    string UnitCode,
    string Quantity,
    string UnitPrice,
    string DiscountPercent,
    string VatRateCode,
    string VatPercent,
    string Net,
    string Vat,
    string Gross,
    string? UnitCost,
    string? NewUnitPrice = null,
    string? CreditableQuantity = null,
    string? CurrentUnitPrice = null,
    Guid? CharacteristicId = null,
    string? Characteristic = null);
