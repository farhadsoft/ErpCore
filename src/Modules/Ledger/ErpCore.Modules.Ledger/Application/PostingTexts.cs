using ErpCore.Modules.Inventory.Contracts;

namespace ErpCore.Modules.Ledger.Application;

/// <summary>
/// What a new journal entry says about itself, in the language of the company's book (the language its chart is named in). Only new
/// entries use these: a posted entry's text is never rewritten. No text holds an internal id; the ordinary wording is not taken from an
/// official list, so a native reader and the accountant check it.
/// </summary>
internal static class PostingTexts
{
    private const int MaxLength = 200;

    private static bool Az(string language) => language == "az";

    public static string SalesInvoice(string language, string number) =>
        Cut(Az(language) ? $"Satış qaiməsi {number}" : $"Sales invoice {number}");

    public static string SalesCreditNote(string language, string number) =>
        Cut(Az(language) ? $"Kredit qaiməsi {number}" : $"Sales credit note {number}");

    /// <summary>A payment names its invoice when the sales module knows it; it never falls back to the payment's id.</summary>
    public static string Payment(string language, bool cash, string? invoiceNumber)
    {
        var method = Az(language) ? (cash ? "nağd" : "bank") : (cash ? "cash" : "bank");
        if (string.IsNullOrWhiteSpace(invoiceNumber))
        {
            return Cut(Az(language) ? $"Ödəniş ({method})" : $"Payment ({method})");
        }

        return Cut(Az(language) ? $"Ödəniş, qaimə {invoiceNumber} ({method})" : $"Payment, invoice {invoiceNumber} ({method})");
    }

    public static string Stock(string language, string kind) => Cut(kind switch
    {
        StockMovementKinds.Receipt => Az(language) ? "Mal mədaxili" : "Stock receipt",
        StockMovementKinds.Issue => Az(language) ? "Mal məxarici" : "Stock issue",
        StockMovementKinds.Opening => Az(language) ? "Malların ilkin qalığı" : "Opening stock",
        StockMovementKinds.OpeningCancel => Az(language) ? "Malların ilkin qalığının ləğvi" : "Opening stock cancelled",
        _ => $"Stock {kind}",
    });

    /// <summary>A count difference: a surplus or a shortage by the value of the stock, not by its quantity.</summary>
    public static string Count(string language, bool surplus) => surplus
        ? Az(language) ? "İnventarizasiya: artıq" : "Stock count surplus"
        : Az(language) ? "İnventarizasiya: əskik" : "Stock count shortage";

    /// <summary>
    /// The text of the storno entry. The two old texts that were only an internal id (a payment's, and a reversal's) give the bare word;
    /// any other text follows it.
    /// </summary>
    public static string Reversal(string language, string oldText, Guid sourceEventId)
    {
        var word = Az(language) ? "Storno" : "Reversal";
        var id = sourceEventId.ToString();
        if (oldText == $"Payment {id}" || oldText == $"Reversal of entry {id}")
        {
            return word;
        }

        return Cut($"{word}: {oldText}");
    }

    private static string Cut(string text) => text.Length <= MaxLength ? text : text[..MaxLength];
}
