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
        ["ANB-1", "KAB-3x2.5", "", "120,5", "1,85", "Kabel 3x2.5 mm"],
        ["ANB-1", "ROZ-01", "Ag", "40", "3,2", "Rozetka ikili"],
    ];

    /// <summary>The workbook; the characteristic's column is in it only for a company that uses characteristics.</summary>
    public static ExportFile Write(Currency currency, string? language, bool characteristics)
    {
        var (chosen, texts) = ImportTemplateTexts.For(language);
        var words = OpeningTemplateWords.For(chosen);
        var shown = OpeningFileReader.Columns
            .Index()
            .Where(column => characteristics || column.Item.Name != OpeningFileReader.Characteristic)
            .ToList();
        string[] headers = [.. shown.Select(column => column.Item.Label(chosen))];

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
                    OpeningFileReader.UnitCost => $"{Format(texts.Money, currency.Code)} {words.Decimals} {words.Cost}",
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
        notes.AddRange(Examples.Select(IReadOnlyList<string> (example) => [.. shown.Select(column => example[column.Index])]));

        return ImportTemplateWriter.Write("opening-stock", words.Sheet, headers, texts.Sheet, notes);
    }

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

    public required string Name { get; init; }

    public required string Once { get; init; }

    public required string OncePerValue { get; init; }

    public required string Again { get; init; }

    private static readonly OpeningTemplateWords English = new()
    {
        Sheet = "Opening stock",
        Warehouse = "The code of a warehouse you already have.",
        Product = "The code of a product you already have.",
        Characteristic = "Only for a product that tracks a characteristic: its value. Leave it empty for other products.",
        Decimals = "It is rounded to 4 decimals.",
        NoStock = "A row with 0 or nothing is skipped.",
        Cost = "What one unit cost you, without VAT; more than zero.",
        Name = "For your own reading; it is not loaded.",
        Once = "Write a product once for each warehouse. The date is chosen on the screen and is the same for the whole file.",
        OncePerValue = "Write a product once for each warehouse and value of its characteristic. The date is chosen on the screen and is the same for the whole file.",
        Again = "The same file can be loaded again: only what a row has more than the book is added. A row with less than the book is not loaded: count it.",
    };

    private static readonly OpeningTemplateWords Azerbaijani = new()
    {
        Sheet = "İlkin qalıqlar",
        Warehouse = "Şirkətdə artıq olan anbarın kodu.",
        Product = "Şirkətdə artıq olan malın kodu.",
        Characteristic = "Yalnız seriyası izlənən mal üçün: seriya. Başqa mallarda boş saxlayın.",
        Decimals = "4 onluq rəqəmə qədər yuvarlaqlaşdırılır.",
        NoStock = "0 yazılmış və ya boş sətir ötürülür.",
        Cost = "Bir vahidin sizə başa gəldiyi məbləğ, ƏDV-siz; sıfırdan böyük.",
        Name = "Yalnız sizin üçündür, yüklənmir.",
        Once = "Hər malı hər anbar üçün bir dəfə yazın. Tarix ekranda seçilir və bütün fayl üçün eynidir.",
        OncePerValue = "Hər malı hər anbar və hər seriya üçün bir dəfə yazın. Tarix ekranda seçilir və bütün fayl üçün eynidir.",
        Again = "Eyni faylı yenidən yükləmək olar: sətirdə qeydiyyatdakından artıq olan miqdar əlavə edilir. Qeydiyyatdakından az olan sətir yüklənmir: onu sayın.",
    };

    private static readonly OpeningTemplateWords Ukrainian = new()
    {
        Sheet = "Початкові залишки",
        Warehouse = "Код складу, який уже є в компанії.",
        Product = "Код товару, який уже є в компанії.",
        Characteristic = "Лише для товару, у якого ведеться характеристика: її значення. Для інших товарів залиште порожнім.",
        Decimals = "Округлюється до 4 знаків після коми.",
        NoStock = "Рядок із 0 або порожньою клітинкою пропускається.",
        Cost = "Скільки коштувала вам одна одиниця, без ПДВ; більше нуля.",
        Name = "Лише для вас, не завантажується.",
        Once = "Пишіть товар один раз для кожного складу. Дата вибирається на екрані й однакова для всього файлу.",
        OncePerValue = "Пишіть товар один раз для кожного складу й значення характеристики. Дата вибирається на екрані й однакова для всього файлу.",
        Again = "Той самий файл можна завантажити ще раз: додається лише те, чого в рядку більше, ніж в обліку. Рядок, де менше, ніж в обліку, не завантажується: порахуйте товар.",
    };

    private static readonly OpeningTemplateWords Polish = new()
    {
        Sheet = "Stany początkowe",
        Warehouse = "Kod magazynu, który firma już ma.",
        Product = "Kod produktu, który firma już ma.",
        Characteristic = "Tylko dla produktu z cechą: jej wartość. Dla innych produktów zostaw puste.",
        Decimals = "Zaokrąglana do 4 miejsc po przecinku.",
        NoStock = "Wiersz z 0 lub pustą komórką jest pomijany.",
        Cost = "Ile kosztowała jedna jednostka, bez VAT; więcej niż zero.",
        Name = "Tylko dla Ciebie, nie jest wczytywana.",
        Once = "Wpisz produkt raz dla każdego magazynu. Datę wybiera się na ekranie i jest ona wspólna dla całego pliku.",
        OncePerValue = "Wpisz produkt raz dla każdego magazynu i wartości cechy. Datę wybiera się na ekranie i jest ona wspólna dla całego pliku.",
        Again = "Ten sam plik można wczytać ponownie: dodawane jest tylko to, czego w wierszu jest więcej niż w ewidencji. Wiersz z mniejszą ilością nie jest wczytywany: policz towar.",
    };

    public static OpeningTemplateWords For(string language) => language switch
    {
        "az" => Azerbaijani,
        "uk" => Ukrainian,
        "pl" => Polish,
        _ => English,
    };
}
