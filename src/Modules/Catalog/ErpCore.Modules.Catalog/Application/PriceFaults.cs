using System.Globalization;
using System.Text.Json.Serialization;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>
/// One reason a price is not written, told so the user can fix it (decision 174): the row as the screen numbers it, the product, the
/// price list, what is wrong and what to do. A refusal carries every one of them in the <c>faults</c> extension.
/// </summary>
internal sealed record PriceFault(
    [property: JsonIgnore] string Code,
    [property: JsonIgnore] string Path,
    string Kind,
    string Message)
{
    /// <summary>1 for the first row of the document; null when the fault is not about a row.</summary>
    public int? Row { get; init; }

    public Guid? ProductId { get; init; }

    public string? ProductCode { get; init; }

    public string? ProductName { get; init; }

    public Guid? PriceListId { get; init; }

    public string? PriceListName { get; init; }

    public DateOnly? Date { get; init; }

    /// <summary>The price the user typed.</summary>
    public string? Price { get; init; }

    /// <summary>The price another document has set for the same list, product and date.</summary>
    public string? SetPrice { get; init; }

    public Guid? DocumentId { get; init; }

    public string? DocumentNumber { get; init; }

    /// <summary>What to do: <c>line</c> (remove it), <c>cell</c> (clear or correct it), <c>date</c>, <c>list</c> or <c>document</c> (unpost the other one).</summary>
    public string? Fix { get; init; }
}

/// <summary>A product as a fault names it, and its row in the document when there is one.</summary>
internal sealed record PriceFaultProduct(Guid Id, string Code, string Name, int? Row = null)
{
    public string Where => Row is { } row
        ? string.Create(CultureInfo.InvariantCulture, $"Line {row}, {Name} ({Code})")
        : $"{Name} ({Code})";
}

/// <summary>The faults of a price document and of a price on the product card, and the refusal made of them.</summary>
internal static class PriceFaults
{
    public const string AlreadySetCode = "catalog.price_setting.already_set";

    private const string InvalidCode = "catalog.price_setting.invalid";

    /// <summary>Another posted document has set the price of the same list, product and date (decision 173).</summary>
    public static PriceFault AlreadySet(
        PriceFaultProduct product,
        Guid priceListId,
        string priceListName,
        DateOnly date,
        string price,
        string setPrice,
        Guid documentId,
        string? documentNumber,
        string path,
        string fix)
    {
        var number = documentNumber ?? documentId.ToString();
        var remedy = fix switch
        {
            "line" => "Remove the line or unpost that document.",
            "cell" => $"Clear the {priceListName} box or unpost that document.",
            _ => "Unpost that document.",
        };
        return new PriceFault(
            AlreadySetCode,
            path,
            "already_set",
            $"{product.Where}: the {priceListName} price for {Day(date)} is already set, {setPrice} ({number}). {remedy}")
        {
            Row = product.Row,
            ProductId = product.Id,
            ProductCode = product.Code,
            ProductName = product.Name,
            PriceListId = priceListId,
            PriceListName = priceListName,
            Date = date,
            Price = price,
            SetPrice = setPrice,
            DocumentId = documentId,
            DocumentNumber = documentNumber,
            Fix = fix,
        };
    }

    public static PriceFault ProductGone(PriceFaultProduct product, string path) =>
        new(
            InvalidCode,
            path,
            "product_marked",
            $"{product.Where}: the product is marked for deletion. Remove the line, or take the mark off the product.")
        {
            Row = product.Row,
            ProductId = product.Id,
            ProductCode = product.Code,
            ProductName = product.Name,
            Fix = "line",
        };

    public static PriceFault PriceInvalid(PriceFaultProduct product, Guid priceListId, string priceListName, string price, string path) =>
        new(
            InvalidCode,
            path,
            "price_invalid",
            $"{product.Where}: the {priceListName} price is {price}. Enter a price from 0 to 99999999999999.9999 with at most 4 decimals.")
        {
            Row = product.Row,
            ProductId = product.Id,
            ProductCode = product.Code,
            ProductName = product.Name,
            PriceListId = priceListId,
            PriceListName = priceListName,
            Price = price,
            Fix = "cell",
        };

    public static PriceFault ListCurrency(Guid priceListId, string priceListName, string currency, string companyCurrency, string path) =>
        new(
            InvalidCode,
            path,
            "list_currency",
            $"The price list {priceListName} is in {currency} and the company's currency is {companyCurrency}. Take the list out of the document.")
        {
            PriceListId = priceListId,
            PriceListName = priceListName,
            Fix = "list",
        };

    public static PriceFault DatePast(DateOnly date, DateOnly today) =>
        new(
            "catalog.price_date_past",
            "/documentDate",
            "date_past",
            $"The document date {Day(date)} is before today, {Day(today)}. Choose today or a later date, or allow past dates in the price settings.")
        {
            Date = date,
            Fix = "date",
        };

    /// <summary>
    /// One refusal with every fault. Its code is the first fault's, so the faults come in the order they are checked: what is wrong in
    /// the document itself before what another document has set.
    /// </summary>
    public static Error Refusal(IReadOnlyList<PriceFault> faults)
    {
        ArgumentOutOfRangeException.ThrowIfZero(faults.Count);
        var message = faults.Count == 1
            ? faults[0].Message
            : string.Create(CultureInfo.InvariantCulture, $"The document was not posted, faults: {faults.Count}. The first: {faults[0].Message}");
        return new Error(
            faults[0].Code,
            message,
            faults.GroupBy(fault => fault.Path, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)[.. group.Select(fault => fault.Message)], StringComparer.Ordinal),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["faults"] = faults });
    }

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
