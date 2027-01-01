namespace ErpCore.Infrastructure.Import;

/// <summary>
/// What the files of other programs call the columns that name a product and its unit (ERPCO-957). A word that could mean another column too, such
/// as one for a price or a size, is not here: such a column is refused by its name, never guessed.
/// </summary>
public static class ImportWords
{
    public static IReadOnlyList<string> ProductCode { get; } =
    [
        "Məhsul kodu", "Məhsulun kodu", "Mal kodu", "Malın kodu", "Nomenklatura kodu",
        "Product code", "Item code",
        "Код товару", "Код товара", "Код номенклатуры",
        "Kod towaru", "Kod produktu",
    ];

    public static IReadOnlyList<string> ProductName { get; } =
    [
        "Adı", "Mal", "Malın adı", "Mal adı", "Məhsul", "Məhsulun adı", "Məhsul adı", "Nomenklatura",
        "Product", "Product name", "Item", "Item name",
        "Товар", "Назва товару", "Найменування", "Наименование", "Название", "Наименование товара", "Номенклатура",
        "Towar", "Nazwa towaru", "Nazwa produktu",
    ];

    public static IReadOnlyList<string> Unit { get; } =
    [
        "Vahidi", "Ölçü vahidi", "Ölçü vah.",
        "Unit of measure", "UOM",
        "Одиниця виміру", "Од. виміру", "Од. вим.", "Единица", "Единица измерения", "Ед. изм.",
        "Jednostka miary", "J.m.", "Jm",
    ];

    public static IReadOnlyList<string> Quantity { get; } =
    [
        "Miqdarı", "Qalıq", "Say", "Sayı",
        "Qty",
        "Залишок", "К-сть", "Количество", "Кол-во", "Остаток",
        "Stan",
    ];

    /// <summary>
    /// Which other loads take a column that a file of goods, customers or suppliers does not (ERPCO-960). It is a hint for a person who looks at the
    /// file, so a price may be here; no load reads a column by it. In a file of customers or suppliers a balance is most likely a debt.
    /// </summary>
    public static IReadOnlyList<string> Elsewhere(string header, bool ofParties = false) =>
        IsSalePrice(header) || IsWholesalePrice(header) ? [Prices]
        : IsPurchasePrice(header) ? [Prices, OpeningStock]
        : ofParties && ImportName.IsOneOf(header, Balance) ? [OpeningStock, Debts]
        : ImportName.IsOneOf(header, Quantity) || ImportName.IsOneOf(header, QuantityLabels) ? [OpeningStock]
        : ImportName.IsOneOf(header, Debt) ? [Debts]
        : [];

    /// <summary>What an old program calls its article, which is often the only code it has.</summary>
    public static bool IsArticle(string header) => ImportName.IsOneOf(header, Article);

    /// <summary>A price goods are sold at. Like the two below it does not say whether VAT is in it, so it is a suggestion at most.</summary>
    public static bool IsSalePrice(string header) => ImportName.IsOneOf(header, SalePrice);

    public static bool IsWholesalePrice(string header) => ImportName.IsOneOf(header, WholesalePrice);

    public static bool IsPurchasePrice(string header) => ImportName.IsOneOf(header, PurchasePrice);

    /// <summary>
    /// A balance of a customer or a supplier, which either side may owe. No load takes it for a debt by its name; a person says that it is.
    /// </summary>
    public static bool IsPartyBalance(string header) => ImportName.IsOneOf(header, Balance) || ImportName.IsOneOf(header, PartyBalance);

    private const string Prices = "prices";

    private const string OpeningStock = "openingStock";

    private const string Debts = "debts";

    private static readonly string[] SalePrice =
    [
        "Qiymət", "Qiyməti", "Satış qiyməti", "Pərakəndə qiymət",
        "Price", "Sale price", "Selling price", "Retail price",
        "Ціна", "Ціна продажу", "Роздрібна ціна", "Цена", "Цена продажи", "Розничная цена",
        "Cena", "Cena sprzedaży", "Cena detaliczna",
    ];

    private static readonly string[] WholesalePrice =
        ["Topdan qiymət", "Topdansatış qiyməti", "Wholesale price", "Оптова ціна", "Оптовая цена", "Cena hurtowa"];

    private static readonly string[] Article = ["Artikul", "Article", "Артикул", "Artykuł"];

    private static readonly string[] PurchasePrice =
    [
        "Alış qiyməti", "Alış", "Maya", "Maya dəyəri",
        "Purchase price", "Cost", "Unit cost", "Cost price",
        "Ціна закупівлі", "Собівартість", "Цена закупки", "Закупочная цена", "Себестоимость",
        "Cena zakupu", "Koszt",
    ];

    private static readonly string[] QuantityLabels = ["Miqdar", "Quantity", "Stock", "Кількість", "Ilość"];

    private static readonly string[] Balance = ["Qalıq", "Залишок", "Остаток"];

    private static readonly string[] PartyBalance =
        ["Saldo", "Son saldo", "Balans", "Balance", "Сальдо", "Кінцеве сальдо", "Конечное сальдо", "Баланс", "Saldo końcowe", "Bilans"];

    private static readonly string[] Debt =
    [
        "Borc", "Borcu", "Borcumuz", "Qalıq borc", "Borc qalığı", "Debitor borc", "Kreditor borc",
        "Debt", "Our debt", "Unpaid amount",
        "Борг", "Наш борг", "Сума боргу", "Заборгованість", "Долг", "Наш долг", "Сумма долга", "Задолженность",
        "Dług", "Kwota długu", "Należność", "Zobowiązanie",
    ];
}
