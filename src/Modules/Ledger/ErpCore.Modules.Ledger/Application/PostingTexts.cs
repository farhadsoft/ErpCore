using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Payments.Contracts;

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
    public static string Payment(string language, string method, string? invoiceNumber) =>
        Settlement(language, Az(language) ? "Ödəniş" : "Payment", method, invoiceNumber);

    /// <summary>Money given back, in the words of the payment list; it names its invoice the way a payment does.</summary>
    public static string Refund(string language, string method, string? invoiceNumber) =>
        Settlement(language, Az(language) ? "Pul qaytarılması" : "Money returned", method, invoiceNumber);

    /// <summary>Money received on an order before its invoice. The order's number is the sales module's and is not read here.</summary>
    public static string Advance(string language, string method) =>
        Settlement(language, Az(language) ? "Alınmış avans" : "Advance received", method, invoiceNumber: null);

    public static string AdvanceRefund(string language, string method) =>
        Settlement(language, Az(language) ? "Avansın qaytarılması" : "Advance given back", method, invoiceNumber: null);

    /// <summary>The money a company starts with: a till's cash or the bank's balance.</summary>
    public static string OpeningMoney(string language, string method) => method == PaymentMethods.Cash
        ? Az(language) ? "Kassanın ilkin qalığı" : "Opening cash"
        : Az(language) ? "Bankın ilkin qalığı" : "Opening bank balance";

    /// <summary>Money moved between a till and the bank names its document and where it went.</summary>
    public static string Transfer(string language, string number, string toMethod) => Cut(toMethod == PaymentMethods.Cash
        ? Az(language) ? $"Pul köçürməsi {number} (bankdan kassaya)" : $"Transfer {number} (bank to till)"
        : Az(language) ? $"Pul köçürməsi {number} (kassadan banka)" : $"Transfer {number} (till to bank)");

    public static string OwnerMoney(string language, string number, bool moneyIn) => Cut(moneyIn
        ? Az(language) ? $"Sahibkar pul qoydu {number}" : $"Money from the owner {number}"
        : Az(language) ? $"Sahibkar pul götürdü {number}" : $"Money to the owner {number}");

    /// <summary>A payment to a supplier names its document, never the supplier.</summary>
    public static string SupplierPayment(string language, string number) =>
        Cut(Az(language) ? $"Təchizatçıya ödəniş {number}" : $"Payment to supplier {number}");

    /// <summary>A debt to a supplier from before the money start date. It has no document number, and the supplier is not named.</summary>
    public static string SupplierOpeningDebt(string language) =>
        Az(language) ? "Təchizatçıya ilkin borc" : "Opening debt to a supplier";

    /// <summary>An invoice paid from an advance; it names its invoice the way a payment does, and no method, because no money moves.</summary>
    public static string AdvanceApplied(string language, string? invoiceNumber)
    {
        var word = Az(language) ? "Avansdan ödəniş" : "Paid from advance";
        return string.IsNullOrWhiteSpace(invoiceNumber)
            ? word
            : Cut(Az(language) ? $"{word}, qaimə {invoiceNumber}" : $"{word}, invoice {invoiceNumber}");
    }

    /// <summary>A debt from before the money start date; it names the old document, never the customer.</summary>
    public static string OpeningDebt(string language, string number) =>
        Cut(Az(language) ? $"İlkin borc {number}" : $"Opening debt {number}");

    /// <summary>An advance from before the money start date; it names the old document, never the customer.</summary>
    public static string OpeningAdvance(string language, string number) =>
        Cut(Az(language) ? $"Müştərinin ilkin avansı, {number}" : $"Opening advance of a customer, {number}");

    private static string Settlement(string language, string word, string method, string? invoiceNumber)
    {
        var how = method switch
        {
            PaymentMethods.Cash => Az(language) ? "nağd" : "cash",
            PaymentMethods.Card => Az(language) ? "kart" : "card",
            _ => "bank",
        };
        if (string.IsNullOrWhiteSpace(invoiceNumber))
        {
            return Cut($"{word} ({how})");
        }

        return Cut(Az(language) ? $"{word}, qaimə {invoiceNumber} ({how})" : $"{word}, invoice {invoiceNumber} ({how})");
    }

    /// <summary>An expense names its document and what it was for, never the comment: that may name a person.</summary>
    public static string Expense(string language, string number, string category)
    {
        var what = category switch
        {
            ExpenseCategories.Rent => Az(language) ? "icarə" : "rent",
            ExpenseCategories.Salary => Az(language) ? "əməkhaqqı" : "salary",
            ExpenseCategories.Transport => Az(language) ? "nəqliyyat" : "transport",
            ExpenseCategories.Utilities => Az(language) ? "kommunal" : "utilities",
            _ => Az(language) ? "digər" : "other",
        };
        return Cut(Az(language) ? $"Xərc {number} ({what})" : $"Expense {number} ({what})");
    }

    public static string Stock(string language, string kind) => Cut(kind switch
    {
        StockMovementKinds.Receipt => Az(language) ? "Mal mədaxili" : "Stock receipt",
        StockMovementKinds.Issue => Az(language) ? "Mal məxarici" : "Stock issue",
        StockMovementKinds.Opening => Az(language) ? "Malların ilkin qalığı" : "Opening stock",
        StockMovementKinds.OpeningCancel => Az(language) ? "Malların ilkin qalığının ləğvi" : "Opening stock cancelled",
        StockMovementKinds.ReceiptCancel => Az(language) ? "Mal mədaxilinin ləğvi" : "Stock receipt cancelled",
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
