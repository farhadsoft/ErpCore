namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// The numbers of old debts, and the one that stands for a customer's whole debt (decision 211). A file without numbers and dates gives a
/// customer one total. Its number goes by the country of the company, never by the language of the user: in another language the same
/// file would pass as a new debt.
/// </summary>
internal static class OldDebtNumbers
{
    private const string Azerbaijani = "Köhnə borc";

    private const string Ukrainian = "Старий борг";

    /// <summary>The number of a total in a company of this country; old debts are kept in Azerbaijan and Ukraine only.</summary>
    public static string TotalIn(string country) => country == "UA" ? Ukrainian : Azerbaijani;

    /// <summary>Whether the number stands for a whole debt, whoever wrote it.</summary>
    public static bool IsTotal(string number) =>
        Fold(number) is var folded && (folded == Fold(Azerbaijani) || folded == Fold(Ukrainian));

    // Not a search: only ı and İ are one with i here, so "Ş-1" and "S-1" stay two numbers (decision 179 changes what is found).
    public static string Fold(string number) => number.Replace('ı', 'i').Replace('İ', 'i').ToUpperInvariant();
}
