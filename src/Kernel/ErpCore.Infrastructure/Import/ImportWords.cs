namespace ErpCore.Infrastructure.Import;

/// <summary>
/// What the files of other programs call the columns that name a product and its unit (ERPCO-957). A word that could mean another column too, such
/// as one for a price or a size, is not here: such a column is refused by its name, never guessed.
/// </summary>
public static class ImportWords
{
    public static IReadOnlyList<string> ProductCode { get; } =
    [
        "Məhsul kodu", "Məhsulun kodu", "Mal kodu", "Malın kodu",
        "Product code", "Item code",
        "Код товару", "Код товара",
        "Kod towaru", "Kod produktu",
    ];

    public static IReadOnlyList<string> ProductName { get; } =
    [
        "Adı", "Mal", "Malın adı", "Mal adı", "Məhsul", "Məhsulun adı", "Məhsul adı",
        "Product", "Product name", "Item", "Item name",
        "Товар", "Назва товару", "Найменування", "Наименование", "Название", "Наименование товара",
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
    /// Which other loads take a column that a file of goods or customers does not (ERPCO-960). It is a hint for a person who looks at the
    /// file, so a price may be here; no load reads a column by it. In a file of customers a balance is most likely what they owe.
    /// </summary>
    public static IReadOnlyList<string> Elsewhere(string header, bool ofCustomers = false) =>
        ImportName.IsOneOf(header, SalePrice) ? [Prices]
        : ImportName.IsOneOf(header, PurchasePrice) ? [Prices, OpeningStock]
        : ofCustomers && ImportName.IsOneOf(header, Balance) ? [OpeningStock, Debts]
        : ImportName.IsOneOf(header, Quantity) || ImportName.IsOneOf(header, QuantityLabels) ? [OpeningStock]
        : ImportName.IsOneOf(header, Debt) ? [Debts]
        : [];

    private const string Prices = "prices";

    private const string OpeningStock = "openingStock";

    private const string Debts = "debts";

    private static readonly string[] SalePrice =
    [
        "Qiymət", "Qiyməti", "Satış qiyməti", "Pərakəndə qiymət", "Topdan qiymət",
        "Price", "Sale price", "Selling price", "Retail price", "Wholesale price",
        "Ціна", "Ціна продажу", "Роздрібна ціна", "Оптова ціна", "Цена", "Цена продажи", "Розничная цена", "Оптовая цена",
        "Cena", "Cena sprzedaży", "Cena detaliczna", "Cena hurtowa",
    ];

    private static readonly string[] PurchasePrice =
    [
        "Alış qiyməti", "Alış", "Maya", "Maya dəyəri",
        "Purchase price", "Cost", "Unit cost", "Cost price",
        "Ціна закупівлі", "Собівартість", "Цена закупки", "Закупочная цена", "Себестоимость",
        "Cena zakupu", "Koszt",
    ];

    private static readonly string[] QuantityLabels = ["Miqdar", "Quantity", "Stock", "Кількість", "Ilość"];

    private static readonly string[] Balance = ["Qalıq", "Залишок", "Остаток"];

    private static readonly string[] Debt =
    [
        "Borc", "Borcu", "Qalıq borc", "Borc qalığı", "Debitor borc",
        "Debt", "Unpaid amount",
        "Борг", "Сума боргу", "Заборгованість", "Долг", "Сумма долга", "Задолженность",
        "Dług", "Kwota długu", "Należność",
    ];
}
