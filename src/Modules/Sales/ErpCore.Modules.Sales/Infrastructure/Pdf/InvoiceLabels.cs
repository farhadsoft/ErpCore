namespace ErpCore.Modules.Sales.Infrastructure.Pdf;

/// <summary>
/// Every fixed word the invoice PDF prints, one set per language. The language follows the seller's country, never the reader's
/// browser. The words are working words until an accountant or a native reader has checked them (GH #839). The three
/// <c>NonPayer</c> words stand on a non-payer's document in place of words that name VAT, net or gross (GH #89).
/// </summary>
internal sealed record InvoiceLabels(
    string Language,
    string InvoiceTitle,
    string ReturnCreditTitle,
    string PriceCreditTitle,
    string Number,
    string IssueDate,
    string SaleDate,
    string DueDate,
    string CorrectsInvoice,
    string Seller,
    string Buyer,
    string TaxId,
    string LineNo,
    string Name,
    string Quantity,
    string Unit,
    string UnitPrice,
    string OldPrice,
    string NewPrice,
    string Difference,
    string Discount,
    string Net,
    string VatRate,
    string VatAmount,
    string Gross,
    string ExemptRate,
    string NotSubjectRate,
    string TotalNet,
    string TotalVat,
    string TotalGross,
    string ExemptSales,
    string ExemptionBasis,
    string DraftWatermark,
    string DraftPending,
    string DraftFooter,
    string UnitWords,
    string NonPayerUnitPrice,
    string NonPayerAmount,
    string NonPayerTaxId,
    string Series,
    string Phone,
    string HandedOver,
    string Received,
    string SignHint,
    string LineWords,
    bool AlwaysPrintSaleDate = false)
{
    /// <summary>The unit codes a product can carry, in the order of every language's <see cref="UnitWords"/>.</summary>
    private static readonly string[] UnitCodes = ["C62", "KGM", "GRM", "LTR", "MTR", "MTK", "HUR", "DAY", "SET", "KMT", "XBX", "XPK", "XRO"];

    /// <summary>The unit as a person reads it; a code with no word prints as it is (GH #914).</summary>
    public string UnitName(string code)
    {
        var index = Array.IndexOf(UnitCodes, code);
        return index < 0 ? code : UnitWords.Split('|')[index];
    }

    /// <summary>The number of lines with its word: one, a few (2 to 4 in Ukrainian and Polish), many.</summary>
    public string LineCount(int count)
    {
        var words = LineWords.Split('|');
        var few = count % 10 is >= 2 and <= 4 && count % 100 is < 12 or > 14;
        var one = Language == "uk" ? count % 10 == 1 && count % 100 != 11 : count == 1;
        return $"{count} {(one ? words[0] : few ? words[1] : words[2])}";
    }

    public static InvoiceLabels English { get; } = new(
        "en", "Invoice", "Credit note", "Credit note (price reduction)",
        "№", "Issue date", "Sale date", "Due date", "Corrects invoice {0}",
        "Seller", "Buyer", "Tax ID",
        "No.", "Name", "Qty", "Unit", "Unit price", "Old price", "New price", "Difference", "Disc. %",
        "Net", "VAT %", "VAT", "Amount",
        "exempt", "not subject", "Net total", "VAT", "Total",
        "Exempt from VAT", "Basis of exemption",
        "DRAFT", "assigned on posting", "Preview: not an accounting document.",
        "pcs|kg|g|l|m|m²|h|day|set|km|box|pack|roll",
        "Unit price", "Amount", "Tax ID", "Series: {0}",
        "Phone:", "Handed over by:", "Received by:", "(name, signature)", "line|lines|lines");

    public static InvoiceLabels Azerbaijani { get; } = new(
        "az", "Hesab-faktura", "Malın qaytarılması üzrə qaimə", "Hesab-fakturaya düzəliş",
        "№", "Tarix", "Satış tarixi", "Son ödəniş tarixi", "{0} nömrəli hesab-fakturaya",
        "Satıcı", "Alıcı", "VÖEN",
        "Sıra №-si", "Malın (işin, xidmətin) adı", "Miqdarı", "Ölçü vahidi", "Vahidinin satış qiyməti",
        "Əvvəlki qiymət", "Yeni qiymət", "Fərq", "Endirim, %",
        "ƏDV-siz məbləğ", "ƏDV dərəcəsi", "ƏDV məbləği", "Yekun məbləğ",
        "azad", "cəlb olunmur", "ƏDV-siz cəmi", "ƏDV", "Yekun məbləğ",
        "ƏDV-dən azad olunan", "ƏDV-dən azad olmanın əsası",
        "QARALAMA", "təsdiqləndikdən sonra", "Önbaxış: mühasibat sənədi deyil.",
        "ədəd|kq|q|l|m|m²|saat|gün|dəst|km|qutu|paket|rulon",
        "Vahidinin satış qiyməti", "Yekun məbləğ", "VÖEN", "Seriya: {0}",
        "Tel.:", "Təhvil verdi:", "Təhvil aldı:", "(ad, soyad, imza)", "sətir|sətir|sətir");

    public static InvoiceLabels Ukrainian { get; } = new(
        "uk", "Рахунок-фактура", "Коригувальний рахунок", "Коригувальний рахунок (зниження ціни)",
        "№", "Дата складання", "Дата постачання", "Сплатити до", "До рахунку-фактури № {0}",
        "Постачальник", "Покупець", "Податковий номер",
        "№ з/п", "Найменування товару (послуги)", "К-сть", "Од. виміру", "Ціна",
        "Попередня ціна", "Нова ціна", "Різниця", "Знижка, %",
        "Сума без ПДВ", "Ставка ПДВ", "Сума ПДВ", "Сума з ПДВ",
        "звільн.", "не об’єкт", "Разом без ПДВ", "ПДВ", "Всього",
        "Звільнено від ПДВ", "Підстава звільнення",
        "ЧЕРНЕТКА", "після проведення", "Попередній перегляд: не є бухгалтерським документом.",
        "шт.|кг|г|л|м|м²|год|дн.|компл.|км|кор.|уп.|рул.",
        "Ціна", "Сума", "Податковий номер", "Серія: {0}",
        "Тел.:", "Передано:", "Отримано:", "(прізвище, ім’я, підпис)", "рядок|рядки|рядків");

    public static InvoiceLabels Polish { get; } = new(
        "pl", "Faktura", "Faktura korygująca", "Faktura korygująca (obniżka ceny)",
        "Nr", "Data wystawienia", "Data sprzedaży", "Termin płatności", "Dotyczy faktury {0}",
        "Sprzedawca", "Nabywca", "NIP",
        "Lp.", "Nazwa towaru lub usługi", "Ilość", "J.m.", "Cena jedn. netto",
        "Cena przed korektą", "Cena po korekcie", "Różnica", "Rabat, %",
        "Wartość netto", "Stawka VAT", "Kwota VAT", "Wartość brutto",
        "zw", "np", "Razem netto", "Razem VAT", "Razem do zapłaty",
        "Sprzedaż zwolniona", "Podstawa zwolnienia",
        "WERSJA ROBOCZA", "po zaksięgowaniu", "Podgląd: to nie jest dokument księgowy.",
        "szt.|kg|g|l|m|m²|godz.|dn.|kpl.|km|pud.|opak.|rol.",
        "Cena jedn.", "Wartość", "NIP", "Seria: {0}",
        "Tel.:", "Wydający:", "Odbierający:", "(imię, nazwisko, podpis)", "wiersz|wiersze|wierszy");

    public static InvoiceLabels German { get; } = new(
        "de", "Rechnung", "Rechnungskorrektur", "Rechnungskorrektur (Preisminderung)",
        "Nr.", "Ausstellungsdatum", "Liefer-/Leistungsdatum", "Zahlbar bis", "Zur Rechnung {0}",
        "Verkäufer", "Käufer", "Steuernummer / USt-IdNr.",
        "Pos.", "Bezeichnung", "Menge", "Einheit", "Einzelpreis (netto)",
        "Alter Preis", "Neuer Preis", "Differenz", "Rabatt, %",
        "Netto", "USt %", "USt", "Brutto",
        "befreit", "nicht stb.", "Summe netto", "Umsatzsteuer", "Gesamtbetrag",
        "Steuerbefreite Umsätze", "Grund der Steuerbefreiung",
        "ENTWURF", "nach dem Buchen", "Vorschau: kein Buchhaltungsbeleg.",
        "Stk.|kg|g|l|m|m²|Std.|Tag|Satz|km|Box|Pck.|Rolle",
        "Einzelpreis", "Betrag", "Steuernummer", "Serie: {0}",
        "Tel.:", "Übergeben von:", "Erhalten von:", "(Name, Unterschrift)", "Position|Positionen|Positionen",
        AlwaysPrintSaleDate: true);

    /// <summary>The words for a company in that country (ISO 3166 alpha-2). Any other country, or none, reads English.</summary>
    public static InvoiceLabels For(string? countryCode) => countryCode?.Trim().ToUpperInvariant() switch
    {
        "AZ" => Azerbaijani,
        "UA" => Ukrainian,
        "PL" => Polish,
        "DE" => German,
        _ => English,
    };
}
