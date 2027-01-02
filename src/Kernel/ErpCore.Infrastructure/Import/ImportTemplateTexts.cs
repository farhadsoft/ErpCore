namespace ErpCore.Infrastructure.Import;

/// <summary>The words of a template's explanation sheet in one language, for every module that offers a file to fill in. A <c>{0}</c> is filled by its template service.</summary>
public sealed record ImportTemplateTexts
{
    public required string Sheet { get; init; }

    public required string Column { get; init; }

    public required string Required { get; init; }

    public required string Rule { get; init; }

    public required string Yes { get; init; }

    public required string No { get; init; }

    public required string MaxLength { get; init; }

    public required string AsText { get; init; }

    public required string Number { get; init; }

    public required string Money { get; init; }

    public required string Date { get; init; }

    public required string Boolean { get; init; }

    public required string OneOf { get; init; }

    public required string WhenEmpty { get; init; }

    public required string KindWhenEmpty { get; init; }

    public required string Rules { get; init; }

    public required string FirstRow { get; init; }

    public required string Again { get; init; }

    public required string NoFormulas { get; init; }

    public required string Bounds { get; init; }

    public required string Csv { get; init; }

    public required string NotLoaded { get; init; }

    public required string Examples { get; init; }

    public required string FolderPath { get; init; }

    public required string KeptBySeries { get; init; }

    private static readonly ImportTemplateTexts English = new()
    {
        Sheet = "Explanation",
        Column = "Column",
        Required = "Required",
        Rule = "What to write",
        Yes = "yes",
        No = "no",
        MaxLength = "Up to {0} characters.",
        AsText = "Keep the column formatted as text, or leading zeros are lost.",
        Number = "A number, with a comma or a point before the decimals.",
        Money = "An amount in {0}, with a comma or a point before the decimals.",
        Date = "A date: a date cell, or text such as 2026-12-31.",
        Boolean = "yes or no.",
        OneOf = "One of: {0}.",
        WhenEmpty = "Empty means {0}.",
        KindWhenEmpty = "Empty means {0} with a tax ID and {1} without one.",
        Rules = "Rules",
        FirstRow = "Write the rows on the first sheet. Do not change the column names; a column you do not need can be deleted.",
        Again = "A record the company already has is skipped and never changed, so the same file can be loaded again.",
        NoFormulas = "A row with a formula or a line break in a cell is not accepted.",
        Bounds = "At most {0} rows, {1} columns, {2} characters in a cell and {3} MB.",
        Csv = "Save the file as XLSX. A CSV file must be UTF-8.",
        NotLoaded = "These fields cannot be loaded from a file: {0}.",
        Examples = "Examples",
        FolderPath = "The group's name, or its whole path with \" / \" between the names, for example Cables / Copper. A group that is not there is created.",
        KeptBySeries = "yes is for goods only, and only when Settings > Warehouse settings > Stock by series is on.",
    };

    private static readonly ImportTemplateTexts Azerbaijani = new()
    {
        Sheet = "İzah",
        Column = "Sütun",
        Required = "Məcburi",
        Rule = "Nə yazılır",
        Yes = "bəli",
        No = "xeyr",
        MaxLength = "Ən çox {0} simvol.",
        AsText = "Sütunun formatı mətn olaraq qalsın, əks halda əvvəldəki sıfırlar itir.",
        Number = "Ədəd; onluq hissədən əvvəl vergül və ya nöqtə.",
        Money = "{0} ilə məbləğ; onluq hissədən əvvəl vergül və ya nöqtə.",
        Date = "Tarix: tarix xanası və ya 2026-12-31 kimi mətn.",
        Boolean = "bəli və ya xeyr.",
        OneOf = "Bunlardan biri: {0}.",
        WhenEmpty = "Boş xana: {0}.",
        KindWhenEmpty = "Boş xana: VÖEN varsa {0}, yoxdursa {1}.",
        Rules = "Qaydalar",
        FirstRow = "Sətirləri birinci vərəqə yazın. Sütun adlarını dəyişməyin; lazım olmayan sütunu silmək olar.",
        Again = "Şirkətdə artıq olan qeyd ötürülür və heç vaxt dəyişdirilmir, ona görə eyni faylı yenidən yükləmək olar.",
        NoFormulas = "Xanasında düstur və ya sətir keçidi olan sətir qəbul edilmir.",
        Bounds = "Ən çox {0} sətir, {1} sütun, bir xanada {2} simvol və {3} MB.",
        Csv = "Faylı XLSX kimi saxlayın. CSV faylı UTF-8 olmalıdır.",
        NotLoaded = "Bu sahələr fayldan yüklənmir: {0}.",
        Examples = "Nümunələr",
        FolderPath = "Qrupun adı və ya tam yolu; adların arasında \" / \" yazılır, məsələn Kabellər / Mis. Olmayan qrup yaradılır.",
        KeptBySeries = "bəli yalnız mal üçündür və yalnız Tənzimləmələr > Anbar tənzimləmələri > Məhsullarda seriya uçotu yandırılıbsa yazılır.",
    };

    private static readonly ImportTemplateTexts Ukrainian = new()
    {
        Sheet = "Пояснення",
        Column = "Стовпець",
        Required = "Обов'язково",
        Rule = "Що писати",
        Yes = "так",
        No = "ні",
        MaxLength = "До {0} символів.",
        AsText = "Залиште для стовпця текстовий формат, інакше початкові нулі зникнуть.",
        Number = "Число з комою або крапкою перед дробовою частиною.",
        Money = "Сума у {0} з комою або крапкою перед дробовою частиною.",
        Date = "Дата: клітинка з датою або текст, наприклад 2026-12-31.",
        Boolean = "так або ні.",
        OneOf = "Одне з: {0}.",
        WhenEmpty = "Порожня клітинка означає {0}.",
        KindWhenEmpty = "Порожня клітинка означає: {0}, якщо є податковий номер, і {1}, якщо його немає.",
        Rules = "Правила",
        FirstRow = "Пишіть рядки на першому аркуші. Не змінюйте назви стовпців; непотрібний стовпець можна видалити.",
        Again = "Запис, який компанія вже має, пропускається і ніколи не змінюється, тому той самий файл можна завантажити ще раз.",
        NoFormulas = "Рядок із формулою або розривом рядка в клітинці не приймається.",
        Bounds = "Не більше {0} рядків, {1} стовпців, {2} символів у клітинці та {3} МБ.",
        Csv = "Збережіть файл як XLSX. Файл CSV має бути в UTF-8.",
        NotLoaded = "Ці поля не завантажуються з файлу: {0}.",
        Examples = "Приклади",
        FolderPath = "Назва групи або повний шлях; між назвами \" / \", наприклад Кабелі / Мідні. Групу, якої немає, буде створено.",
        KeptBySeries = "так лише для товару і лише коли ввімкнено Налаштування > Налаштування складу > Облік товарів за серіями.",
    };

    private static readonly ImportTemplateTexts Polish = new()
    {
        Sheet = "Objaśnienie",
        Column = "Kolumna",
        Required = "Wymagane",
        Rule = "Co wpisać",
        Yes = "tak",
        No = "nie",
        MaxLength = "Do {0} znaków.",
        AsText = "Zostaw kolumnę w formacie tekstowym, inaczej znikną zera na początku.",
        Number = "Liczba z przecinkiem lub kropką przed częścią dziesiętną.",
        Money = "Kwota w {0} z przecinkiem lub kropką przed częścią dziesiętną.",
        Date = "Data: komórka z datą lub tekst, na przykład 2026-12-31.",
        Boolean = "tak lub nie.",
        OneOf = "Jedna z wartości: {0}.",
        WhenEmpty = "Pusta komórka oznacza {0}.",
        KindWhenEmpty = "Pusta komórka oznacza: {0}, gdy jest NIP, i {1}, gdy go nie ma.",
        Rules = "Zasady",
        FirstRow = "Wpisuj wiersze w pierwszym arkuszu. Nie zmieniaj nazw kolumn; niepotrzebną kolumnę można usunąć.",
        Again = "Zapis, który firma już ma, jest pomijany i nigdy nie jest zmieniany, więc ten sam plik można wczytać ponownie.",
        NoFormulas = "Wiersz z formułą lub podziałem wiersza w komórce nie jest przyjmowany.",
        Bounds = "Najwyżej {0} wierszy, {1} kolumn, {2} znaków w komórce i {3} MB.",
        Csv = "Zapisz plik jako XLSX. Plik CSV musi być w UTF-8.",
        NotLoaded = "Tych pól nie można wczytać z pliku: {0}.",
        Examples = "Przykłady",
        FolderPath = "Nazwa grupy lub cała ścieżka z \" / \" między nazwami, na przykład Kable / Miedziane. Brakująca grupa zostanie utworzona.",
        KeptBySeries = "tak tylko dla towaru i tylko gdy włączono Ustawienia > Ustawienia magazynu > Ewidencja według serii.",
    };

    /// <summary>The words of an interface language; English for any other.</summary>
    public static (string Language, ImportTemplateTexts Texts) For(string? language) => language switch
    {
        "az" => ("az", Azerbaijani),
        "uk" => ("uk", Ukrainian),
        "pl" => ("pl", Polish),
        _ => ("en", English),
    };
}
