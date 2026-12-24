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
        ["ANB-1", "KAB-3x2.5", "120,5", "1,85", "Kabel 3x2.5 mm"],
        ["ANB-1", "ROZ-01", "40", "3,2", "Rozetka ikili"],
    ];

    public static ExportFile Write(Currency currency, string? language)
    {
        var (chosen, texts) = ImportTemplateTexts.For(language);
        var words = OpeningTemplateWords.For(chosen);
        string[] headers = [.. OpeningFileReader.Columns.Select(column => column.Label(chosen))];

        var notes = new List<IReadOnlyList<string>> { new[] { texts.Column, texts.Required, texts.Rule } };
        foreach (var (index, column) in OpeningFileReader.Columns.Index())
        {
            notes.Add([
                headers[index],
                OpeningFileReader.IsRequired(column.Name) ? texts.Yes : texts.No,
                column.Name switch
                {
                    OpeningFileReader.Warehouse => $"{words.Warehouse} {texts.AsText}",
                    OpeningFileReader.Code => $"{words.Product} {texts.AsText}",
                    OpeningFileReader.Quantity => $"{texts.Number} {words.Decimals} {words.NoStock}",
                    OpeningFileReader.UnitCost => $"{Format(texts.Money, currency.Code)} {words.Decimals} {words.Cost}",
                    _ => words.Name,
                }]);
        }

        notes.Add([]);
        notes.Add([texts.Rules]);
        notes.Add([texts.FirstRow]);
        notes.Add([words.Once]);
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
        notes.AddRange(Examples);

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

    public required string Decimals { get; init; }

    public required string NoStock { get; init; }

    public required string Cost { get; init; }

    public required string Name { get; init; }

    public required string Once { get; init; }

    public required string Again { get; init; }

    private static readonly OpeningTemplateWords English = new()
    {
        Sheet = "Opening stock",
        Warehouse = "The code of a warehouse you already have.",
        Product = "The code of a product you already have.",
        Decimals = "It is rounded to 4 decimals.",
        NoStock = "A row with 0 or nothing is skipped.",
        Cost = "What one unit cost you, without VAT; more than zero.",
        Name = "For your own reading; it is not loaded.",
        Once = "Write a product once for each warehouse. The date is chosen on the screen and is the same for the whole file.",
        Again = "A row that is already loaded is skipped, so the same file can be loaded again. A changed quantity or cost is refused.",
    };

    private static readonly OpeningTemplateWords Azerbaijani = new()
    {
        Sheet = "İlkin qalıqlar",
        Warehouse = "Şirkətdə artıq olan anbarın kodu.",
        Product = "Şirkətdə artıq olan malın kodu.",
        Decimals = "4 onluq rəqəmə qədər yuvarlaqlaşdırılır.",
        NoStock = "0 yazılmış və ya boş sətir ötürülür.",
        Cost = "Bir vahidin sizə başa gəldiyi məbləğ, ƏDV-siz; sıfırdan böyük.",
        Name = "Yalnız sizin üçündür, yüklənmir.",
        Once = "Hər malı hər anbar üçün bir dəfə yazın. Tarix ekranda seçilir və bütün fayl üçün eynidir.",
        Again = "Artıq yüklənmiş sətir ötürülür, ona görə eyni faylı yenidən yükləmək olar. Dəyişdirilmiş miqdar və ya maya dəyəri qəbul edilmir.",
    };

    private static readonly OpeningTemplateWords Ukrainian = new()
    {
        Sheet = "Початкові залишки",
        Warehouse = "Код складу, який уже є в компанії.",
        Product = "Код товару, який уже є в компанії.",
        Decimals = "Округлюється до 4 знаків після коми.",
        NoStock = "Рядок із 0 або порожньою клітинкою пропускається.",
        Cost = "Скільки коштувала вам одна одиниця, без ПДВ; більше нуля.",
        Name = "Лише для вас, не завантажується.",
        Once = "Пишіть товар один раз для кожного складу. Дата вибирається на екрані й однакова для всього файлу.",
        Again = "Уже завантажений рядок пропускається, тому той самий файл можна завантажити ще раз. Змінена кількість або собівартість не приймається.",
    };

    private static readonly OpeningTemplateWords Polish = new()
    {
        Sheet = "Stany początkowe",
        Warehouse = "Kod magazynu, który firma już ma.",
        Product = "Kod produktu, który firma już ma.",
        Decimals = "Zaokrąglana do 4 miejsc po przecinku.",
        NoStock = "Wiersz z 0 lub pustą komórką jest pomijany.",
        Cost = "Ile kosztowała jedna jednostka, bez VAT; więcej niż zero.",
        Name = "Tylko dla Ciebie, nie jest wczytywana.",
        Once = "Wpisz produkt raz dla każdego magazynu. Datę wybiera się na ekranie i jest ona wspólna dla całego pliku.",
        Again = "Wiersz już wczytany jest pomijany, więc ten sam plik można wczytać ponownie. Zmieniona ilość lub koszt nie jest przyjmowany.",
    };

    public static OpeningTemplateWords For(string language) => language switch
    {
        "az" => Azerbaijani,
        "uk" => Ukrainian,
        "pl" => Polish,
        _ => English,
    };
}
