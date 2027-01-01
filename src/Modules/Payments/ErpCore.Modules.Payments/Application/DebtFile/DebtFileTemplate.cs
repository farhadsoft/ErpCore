using System.Globalization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application.DebtFile;

/// <summary>The workbook a company writes its old debts into: the columns, and a sheet that explains them.</summary>
internal static class DebtFileTemplate
{
    public static ExportFile Write(PartyRole role, Currency currency, string country, string? language)
    {
        var (chosen, texts) = ImportTemplateTexts.For(language);
        var words = DebtTemplateWords.For(chosen);
        var customer = role == PartyRole.Customer;
        var shown = DebtFileReader.Columns(role).Where(column => DebtFileReader.Takes(column.Name, role)).ToList();
        string[] headers = [.. shown.Select(column => column.Label(chosen))];
        var notes = new List<IReadOnlyList<string>> { new[] { texts.Column, texts.Required, texts.Rule } };
        notes.AddRange(shown.Select((column, index) => new[]
        {
            headers[index],
            column.Name is DebtFileReader.Customer or DebtFileReader.Supplier or DebtFileReader.Amount ? texts.Yes : texts.No,
            column.Name switch
            {
                DebtFileReader.Customer => words.Customer,
                DebtFileReader.Supplier => words.Supplier,
                DebtFileReader.TaxId => $"{words.TaxId} {texts.AsText}",
                DebtFileReader.Amount => $"{Format(texts.Money, currency.Code)} {words.Amount}",
                DebtFileReader.Number => $"{words.Number} {texts.AsText}",
                DebtFileReader.DocumentDate => $"{texts.Date} {words.Date}",
                _ => $"{texts.Date} {words.DueDate}",
            },
        }));

        notes.Add([]);
        notes.Add([texts.Rules]);
        notes.Add([texts.FirstRow]);
        notes.Add([customer ? Format(words.Total, OldDebtNumbers.TotalIn(country)) : words.AddedUp]);
        notes.Add([customer ? words.CustomerAgain : words.SupplierAgain]);
        notes.Add([texts.NoFormulas]);
        notes.Add([Format(
            texts.Bounds,
            DebtFileReader.Limits.Rows,
            DebtFileReader.Limits.Columns,
            DebtFileReader.Limits.CellLength,
            DebtFileReader.MaxBytes / (1024 * 1024))]);
        notes.Add([texts.Csv]);
        notes.Add([]);
        notes.Add([texts.Examples]);
        notes.Add(headers);

        // Invented rows, in the order of the columns.
        string[][] examples = customer
            ? [["Sahil Kafe MMC", "1400057421", "250,40", "", "", ""], ["Nur Market", "", "80", "A-15", "2025-11-20", "2025-12-20"]]
            : [["Bakı Topdan MMC", "1400057421", "1200,50"]];
        notes.AddRange(examples);
        return ImportTemplateWriter.Write(
            customer ? "old-debts" : "supplier-debts", customer ? words.CustomerSheet : words.SupplierSheet, headers, texts.Sheet, notes);
    }

    /// <summary>What a column of the file may be, as the template calls it. That a tax ID will do for the name is not said here.</summary>
    public static IReadOnlyList<ImportLookField> Fields(PartyRole role, string? language)
    {
        var (chosen, _) = ImportTemplateTexts.For(language);
        return
        [
            .. DebtFileReader.Columns(role)
                .Where(column => DebtFileReader.Takes(column.Name, role))
                .Select(column => new ImportLookField(column.Name, column.Label(chosen), column.Name == DebtFileReader.Amount)),
        ];
    }

    private static string Format(string text, params object[] values) => string.Format(CultureInfo.InvariantCulture, text, values);
}

/// <summary>The words of the template that are about old debts; the ones every template has are <see cref="ImportTemplateTexts"/>.</summary>
internal sealed record DebtTemplateWords
{
    public required string CustomerSheet { get; init; }

    public required string SupplierSheet { get; init; }

    public required string Customer { get; init; }

    public required string Supplier { get; init; }

    public required string TaxId { get; init; }

    public required string Amount { get; init; }

    public required string Number { get; init; }

    public required string Date { get; init; }

    public required string DueDate { get; init; }

    public required string Total { get; init; }

    public required string AddedUp { get; init; }

    public required string CustomerAgain { get; init; }

    public required string SupplierAgain { get; init; }

    private static readonly DebtTemplateWords English = new()
    {
        CustomerSheet = "Old debts",
        SupplierSheet = "Debts to suppliers",
        Customer = "The name of a customer you already have, written exactly the same.",
        Supplier = "The name of a supplier you already have, written exactly the same.",
        TaxId = "When it is written, the row is found by it and not by the name.",
        Amount = "What is still unpaid; at most 2 decimals. A row with 0 or nothing is skipped.",
        Number = "The number of the old document.",
        Date = "The date of the old document, before the start date.",
        DueDate = "When it has to be paid; not before the document's date.",
        Total = "Without a number and a date the row is the customer's whole debt: it gets the number \"{0}\" and the day before the start date. With them, write one row for each document.",
        AddedUp = "Several rows of one supplier are added up into one debt.",
        CustomerAgain = "A debt that is already written is not loaded again: the row is refused.",
        SupplierAgain = "A supplier whose debt is already written is refused, so nothing is counted twice.",
    };

    private static readonly DebtTemplateWords Azerbaijani = new()
    {
        CustomerSheet = "Köhnə borclar",
        SupplierSheet = "Təchizatçılara borclar",
        Customer = "Proqramda artıq olan müştərinin adı, eynilə yazılmalıdır.",
        Supplier = "Proqramda artıq olan təchizatçının adı, eynilə yazılmalıdır.",
        TaxId = "Yazılıbsa, sətir ada görə yox, VÖEN-ə görə tapılır.",
        Amount = "Hələ ödənilməmiş məbləğ; ən çoxu 2 onluq rəqəm. 0 yazılmış və ya boş sətir ötürülür.",
        Number = "Köhnə sənədin nömrəsi.",
        Date = "Köhnə sənədin tarixi, başlanğıc tarixindən əvvəl.",
        DueDate = "Nə vaxta qədər ödənilməlidir; sənədin tarixindən əvvəl ola bilməz.",
        Total = "Nömrə və tarix yoxdursa, sətir müştərinin bütün borcudur: nömrəsi \"{0}\", tarixi başlanğıc tarixindən bir gün əvvəl olur. Varsa, hər sənəd üçün bir sətir yazın.",
        AddedUp = "Bir təchizatçının bir neçə sətri toplanıb bir borc olur.",
        CustomerAgain = "Artıq yazılmış borc ikinci dəfə yüklənmir: sətir qəbul edilmir.",
        SupplierAgain = "Borcu artıq yazılmış təchizatçı qəbul edilmir, ona görə heç nə iki dəfə sayılmır.",
    };

    private static readonly DebtTemplateWords Ukrainian = new()
    {
        CustomerSheet = "Старі борги",
        SupplierSheet = "Борги постачальникам",
        Customer = "Назва клієнта, який уже є в програмі, написана так само.",
        Supplier = "Назва постачальника, який уже є в програмі, написана так само.",
        TaxId = "Якщо його вказано, рядок шукається за ним, а не за назвою.",
        Amount = "Скільки ще не сплачено; не більше 2 знаків після коми. Рядок із 0 або порожньою клітинкою пропускається.",
        Number = "Номер старого документа.",
        Date = "Дата старого документа, раніше дати початку.",
        DueDate = "Коли треба сплатити; не раніше дати документа.",
        Total = "Без номера й дати рядок означає весь борг клієнта: він отримує номер \"{0}\" і день перед датою початку. З ними пишіть окремий рядок для кожного документа.",
        AddedUp = "Кілька рядків одного постачальника додаються в один борг.",
        CustomerAgain = "Уже записаний борг удруге не завантажується: рядок не приймається.",
        SupplierAgain = "Постачальник, борг якому вже записано, не приймається, тож ніщо не рахується двічі.",
    };

    private static readonly DebtTemplateWords Polish = new()
    {
        CustomerSheet = "Stare długi",
        SupplierSheet = "Długi wobec dostawców",
        Customer = "Nazwa klienta, który już jest w programie, zapisana tak samo.",
        Supplier = "Nazwa dostawcy, który już jest w programie, zapisana tak samo.",
        TaxId = "Gdy jest wpisany, wiersz jest szukany według niego, a nie według nazwy.",
        Amount = "Ile jeszcze nie zapłacono; najwyżej 2 miejsca po przecinku. Wiersz z 0 lub pustą komórką jest pomijany.",
        Number = "Numer starego dokumentu.",
        Date = "Data starego dokumentu, przed datą początkową.",
        DueDate = "Do kiedy trzeba zapłacić; nie wcześniej niż data dokumentu.",
        Total = "Bez numeru i daty wiersz oznacza cały dług klienta: dostaje numer \"{0}\" i dzień przed datą początkową. Z nimi wpisz osobny wiersz dla każdego dokumentu.",
        AddedUp = "Kilka wierszy jednego dostawcy jest sumowanych w jeden dług.",
        CustomerAgain = "Dług już zapisany nie jest wczytywany drugi raz: wiersz nie jest przyjmowany.",
        SupplierAgain = "Dostawca z już zapisanym długiem nie jest przyjmowany, więc nic nie liczy się dwa razy.",
    };

    public static DebtTemplateWords For(string language) => language switch
    {
        "az" => Azerbaijani,
        "uk" => Ukrainian,
        "pl" => Polish,
        _ => English,
    };
}
