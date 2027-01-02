using System.Globalization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Import;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application.OpeningFile;

/// <summary>The workbook a company writes its opening stock into: the columns, and a sheet that explains them.</summary>
internal static class OpeningStockTemplate
{
    /// <summary>Invented rows, in the order of <see cref="OpeningFileReader.Columns"/>.</summary>
    private static readonly IReadOnlyList<IReadOnlyList<string>> Examples =
    [
        ["ANB-1", "KAB-3x2.5", "", "120,5", "1,85", "Kabel 3x2.5 mm", "MTR"],
        ["ANB-1", "ROZ-01", "Ag", "40", "3,2", "Rozetka ikili", "C62"],
    ];

    /// <summary>The columns of a template that has the goods in it: what a row is about first, then what is typed.</summary>
    private static readonly IReadOnlyList<string> Filled =
    [
        OpeningFileReader.Warehouse, OpeningFileReader.Code, OpeningFileReader.ProductName, OpeningFileReader.Unit,
        OpeningFileReader.Characteristic, OpeningFileReader.Quantity, OpeningFileReader.UnitCost,
    ];

    /// <summary>
    /// The workbook; the characteristic's column is in it only for a company that uses characteristics. With <paramref name="goods"/> each
    /// of them has a row in which only the quantity, and a cost that is not known, are left to type.
    /// </summary>
    public static ExportFile Write(
        Currency currency, string? language, bool characteristics, bool vatPayer, OpeningGoods? goods = null)
    {
        var (chosen, texts) = ImportTemplateTexts.For(language);
        var words = OpeningTemplateWords.For(chosen);
        var shown = OpeningFileReader.Columns
            .Index()
            .Where(column => characteristics || column.Item.Name != OpeningFileReader.Characteristic)
            .Where(column => goods is not null || column.Item.Name != OpeningFileReader.Unit)
            .OrderBy(column => goods is null ? column.Index : Position(column.Item.Name))
            .ToList();
        string[] headers = [.. shown.Select(column => Header(column.Item, chosen, vatPayer))];

        var notes = new List<IReadOnlyList<string>> { new[] { texts.Column, texts.Required, texts.Rule } };
        foreach (var (position, (_, column)) in shown.Index())
        {
            notes.Add([
                headers[position],
                OpeningFileReader.IsRequired(column.Name) ? texts.Yes : texts.No,
                column.Name switch
                {
                    OpeningFileReader.Warehouse => $"{words.Warehouse} {texts.AsText}",
                    OpeningFileReader.Code => $"{words.Product} {texts.AsText}",
                    OpeningFileReader.Characteristic => $"{words.Characteristic} {texts.AsText}",
                    OpeningFileReader.Quantity => $"{texts.Number} {words.Decimals} {words.NoStock}",
                    OpeningFileReader.UnitCost => $"{Format(texts.Money, currency.Code)} {words.Decimals} {(vatPayer ? words.Cost : words.PaidCost)}",
                    _ => words.Name,
                }]);
        }

        notes.Add([]);
        notes.Add([texts.Rules]);
        notes.Add([texts.FirstRow]);
        notes.Add([characteristics ? words.OncePerValue : words.Once]);
        notes.Add([words.Again]);
        notes.Add([texts.NoFormulas]);
        notes.Add([Format(
            texts.Bounds,
            OpeningFileReader.Limits.Rows,
            OpeningFileReader.Limits.Columns,
            OpeningFileReader.Limits.CellLength,
            OpeningFileReader.MaxBytes / (1024 * 1024))]);
        notes.Add([texts.Csv]);
        notes.Add([]);
        notes.Add([texts.Examples]);
        notes.Add(headers);
        notes.AddRange(Examples.Select(IReadOnlyList<string> (example) =>
            [.. shown.Select(column => column.Item.Name == OpeningFileReader.Unit ? words.UnitName(example[column.Index]) : example[column.Index])]));

        var point = CultureInfo.GetCultureInfo(chosen);
        var rows = goods?.Rows.Select(IReadOnlyList<string> (row) => [.. shown.Select(column => column.Item.Name switch
        {
            OpeningFileReader.Warehouse => goods.WarehouseCode,
            OpeningFileReader.Code => row.Code,
            OpeningFileReader.ProductName => CellSanitizer.Text(row.Name),
            OpeningFileReader.Unit => words.UnitName(row.UnitCode),
            // More than zero, as a row has to be: a list may hold a price of nothing.
            OpeningFileReader.UnitCost => row.UnitCost is > 0m and var cost ? CostText(cost, point) : "",
            _ => "",
        })]).ToList();
        return ImportTemplateWriter.Write(
            goods is { Parts: > 1 } ? $"opening-stock-{goods.Part}" : "opening-stock", words.Sheet, headers, texts.Sheet, notes, rows);
    }

    /// <summary>Two decimals, else four: the reader refuses a cost written with three, which has two readings.</summary>
    private static string CostText(decimal cost, CultureInfo culture) =>
        cost.ToString(decimal.Round(cost, 2) == cost ? "0.00" : "0.0000", culture);

    /// <summary>The fields a file may carry, called as the template calls them.</summary>
    public static IReadOnlyList<ImportLookField> Fields(string? language, bool characteristics, bool vatPayer)
    {
        var (chosen, _) = ImportTemplateTexts.For(language);
        return [.. OpeningFileReader.Columns
            .Where(column => characteristics || column.Name != OpeningFileReader.Characteristic)
            .Select(column => new ImportLookField(column.Name, Header(column, chosen, vatPayer), OpeningFileReader.IsRequired(column.Name)))];
    }

    /// <summary>A company that pays no VAT is asked for the price it paid, never for a cost "without VAT" (decision 195).</summary>
    private static string Header(ImportName column, string language, bool vatPayer) =>
        !vatPayer && column.Name == OpeningFileReader.UnitCost ? OpeningTemplateWords.For(language).PricePaid : column.Label(language);

    private static int Position(string column) => Filled.Index().First(filled => filled.Item == column).Index;

    private static string Format(string text, params object[] values) => string.Format(CultureInfo.InvariantCulture, text, values);
}

/// <summary>The words of the template that are about opening stock; the ones every template has are <see cref="ImportTemplateTexts"/>.</summary>
internal sealed record OpeningTemplateWords
{
    public required string Sheet { get; init; }

    public required string Warehouse { get; init; }

    public required string Product { get; init; }

    public required string Characteristic { get; init; }

    public required string Decimals { get; init; }

    public required string NoStock { get; init; }

    public required string Cost { get; init; }

    public required string PricePaid { get; init; }

    public required string PaidCost { get; init; }

    public required string Name { get; init; }

    public required string Once { get; init; }

    public required string OncePerValue { get; init; }

    public required string Again { get; init; }

    /// <summary>The names of <see cref="UnitCodes"/> in their order, as the product form calls them.</summary>
    public required string Units { get; init; }

    private static readonly string[] UnitCodes = ["C62", "KGM", "GRM", "LTR", "MTR", "MTK", "HUR", "DAY", "SET", "KMT", "XBX", "XPK", "XRO"];

    /// <summary>The unit as a person reads it; a code with no name is written as it is.</summary>
    public string UnitName(string code)
    {
        var index = Array.IndexOf(UnitCodes, code);
        return index < 0 ? code : Units.Split('|')[index];
    }

    private static readonly OpeningTemplateWords English = new()
    {
        Sheet = "Opening stock",
        Warehouse = "The code or the name of a warehouse you already have.",
        Product = "The code of a product you already have.",
        Characteristic = "Only for a product kept by series: the series. Leave it empty for other products.",
        Decimals = "It is rounded to 4 decimals.",
        NoStock = "A row with 0 or nothing is skipped.",
        Cost = "What one unit cost you, without VAT; more than zero.",
        PricePaid = "Unit price (what you paid)",
        PaidCost = "What you paid for one unit; more than zero.",
        Name = "For your own reading; it is not loaded.",
        Once = "Write a product once for each warehouse. The date is chosen on the screen and is the same for the whole file.",
        OncePerValue = "Write a product once for each warehouse and series. The date is chosen on the screen and is the same for the whole file.",
        Again = "The same file can be loaded again: only what a row has more than the book is added. A row with less than the book is not loaded: count it.",
        Units = "Piece|Kilogram|Gram|Litre|Metre|Square metre|Hour|Day|Set|Kilometre|Box|Pack|Roll",
    };

    private static readonly OpeningTemplateWords Azerbaijani = new()
    {
        Sheet = "İlkin qalıqlar",
        Warehouse = "Şirkətdə artıq olan anbarın kodu və ya adı.",
        Product = "Şirkətdə artıq olan malın kodu.",
        Characteristic = "Yalnız seriyası izlənən mal üçün: seriya. Başqa mallarda boş saxlayın.",
        Decimals = "4 onluq rəqəmə qədər yuvarlaqlaşdırılır.",
        NoStock = "0 yazılmış və ya boş sətir ötürülür.",
        Cost = "Bir vahidin sizə başa gəldiyi məbləğ, ƏDV-siz; sıfırdan böyük.",
        PricePaid = "Vahidin qiyməti (ödədiyiniz)",
        PaidCost = "Bir vahid üçün ödədiyiniz qiymət; sıfırdan böyük.",
        Name = "Yalnız sizin üçündür, yüklənmir.",
        Once = "Hər malı hər anbar üçün bir dəfə yazın. Tarix ekranda seçilir və bütün fayl üçün eynidir.",
        OncePerValue = "Hər malı hər anbar və hər seriya üçün bir dəfə yazın. Tarix ekranda seçilir və bütün fayl üçün eynidir.",
        Again = "Eyni faylı yenidən yükləmək olar: sətirdə qeydiyyatdakından artıq olan miqdar əlavə edilir. Qeydiyyatdakından az olan sətir yüklənmir: onu sayın.",
        Units = "Ədəd|Kiloqram|Qram|Litr|Metr|Kvadrat metr|Saat|Gün|Dəst|Kilometr|Qutu|Paket|Rulon",
    };

    private static readonly OpeningTemplateWords Ukrainian = new()
    {
        Sheet = "Початкові залишки",
        Warehouse = "Код або назва складу, який уже є в компанії.",
        Product = "Код товару, який уже є в компанії.",
        Characteristic = "Лише для товару, який обліковується за серіями: серія. Для інших товарів залиште порожнім.",
        Decimals = "Округлюється до 4 знаків після коми.",
        NoStock = "Рядок із 0 або порожньою клітинкою пропускається.",
        Cost = "Скільки коштувала вам одна одиниця, без ПДВ; більше нуля.",
        PricePaid = "Ціна за одиницю (яку ви сплатили)",
        PaidCost = "Скільки ви сплатили за одну одиницю; більше нуля.",
        Name = "Лише для вас, не завантажується.",
        Once = "Пишіть товар один раз для кожного складу. Дата вибирається на екрані й однакова для всього файлу.",
        OncePerValue = "Пишіть товар один раз для кожного складу й серії. Дата вибирається на екрані й однакова для всього файлу.",
        Again = "Той самий файл можна завантажити ще раз: додається лише те, чого в рядку більше, ніж в обліку. Рядок, де менше, ніж в обліку, не завантажується: порахуйте товар.",
        Units = "Штука|Кілограм|Грам|Літр|Метр|Квадратний метр|Година|День|Набір|Кілометр|Коробка|Упаковка|Рулон",
    };

    private static readonly OpeningTemplateWords Polish = new()
    {
        Sheet = "Stany początkowe",
        Warehouse = "Kod lub nazwa magazynu, który firma już ma.",
        Product = "Kod produktu, który firma już ma.",
        Characteristic = "Tylko dla produktu prowadzonego według serii: seria. Dla innych produktów zostaw puste.",
        Decimals = "Zaokrąglana do 4 miejsc po przecinku.",
        NoStock = "Wiersz z 0 lub pustą komórką jest pomijany.",
        Cost = "Ile kosztowała jedna jednostka, bez VAT; więcej niż zero.",
        PricePaid = "Cena jednostkowa (zapłacona)",
        PaidCost = "Ile zapłacono za jedną jednostkę; więcej niż zero.",
        Name = "Tylko dla Ciebie, nie jest wczytywana.",
        Once = "Wpisz produkt raz dla każdego magazynu. Datę wybiera się na ekranie i jest ona wspólna dla całego pliku.",
        OncePerValue = "Wpisz produkt raz dla każdego magazynu i serii. Datę wybiera się na ekranie i jest ona wspólna dla całego pliku.",
        Again = "Ten sam plik można wczytać ponownie: dodawane jest tylko to, czego w wierszu jest więcej niż w ewidencji. Wiersz z mniejszą ilością nie jest wczytywany: policz towar.",
        Units = "Sztuka|Kilogram|Gram|Litr|Metr|Metr kwadratowy|Godzina|Dzień|Zestaw|Kilometr|Pudełko|Opakowanie|Rolka",
    };

    public static OpeningTemplateWords For(string language) => language switch
    {
        "az" => Azerbaijani,
        "uk" => Ukrainian,
        "pl" => Polish,
        _ => English,
    };
}
