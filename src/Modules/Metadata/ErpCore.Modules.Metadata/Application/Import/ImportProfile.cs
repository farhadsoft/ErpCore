using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Import;

namespace ErpCore.Modules.Metadata.Application.Import;

/// <summary>
/// What a file may carry for one entity. <see cref="Unsupported"/> fields exist but are not loaded from a file yet;
/// <see cref="Defaulted"/> ones are required of a record but not of a row, because the module fills them in; a
/// <see cref="TextOnly"/> value loses its leading zeros in a number cell, so it is refused there unless it has all the digits its
/// country gives it (<see cref="ErpCore.Infrastructure.Records.IRecordProvider.DigitsOf"/>). <see cref="Key"/> is the field a
/// person finds the record by. A <see cref="Needed"/> field must be in every row although a record may be saved without it: a product's
/// code can come from the company's rule, but a file loaded twice finds its products by the code. A <see cref="Folder"/> field holds
/// the path of a folder in a file and the folder's id in a record; the definition hides it from the form, and a file carries it.
/// </summary>
internal sealed record ImportProfile(
    string Entity,
    string Key,
    IReadOnlySet<string> Unsupported,
    IReadOnlySet<string> Defaulted,
    IReadOnlySet<string> TextOnly,
    IReadOnlySet<string> Needed,
    string? Folder = null)
{
    /// <summary>What other programs usually call a field's column (ERPCO-957). A field that is missing here has only its own names.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ColumnWords { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>The short words other programs write for a choice: by field, then by the choice's value.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> ChoiceWords { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>();

    /// <summary>
    /// Fields only a file has, as a definition writes them: the record's own form and API keep them elsewhere. A name holds an
    /// underscore and no <c>x_</c> in front, so that it is never the name of a company's own field.
    /// </summary>
    public IReadOnlyList<JsonObject> FileOnly { get; init; } = [];

    /// <summary>The largest upload; <see cref="Limits"/> bounds what it unpacks to.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    public static readonly ImportLimits Limits = new(
        Rows: 2_000,
        Columns: 30,
        CellLength: 1_000,
        ZipEntries: 200,
        UnpackedBytes: 5 * 1024 * 1024);

    /// <summary>The product's mark "Kept by series" (ERPCO-1099); its card sets it through a route of its own.</summary>
    public const string KeptBySeries = "kept_by_series";

    private static readonly ImportProfile Product = new(
        "product",
        "code",
        new HashSet<string>(StringComparer.Ordinal) { "isActive" },
        new HashSet<string>(StringComparer.Ordinal) { "unit", "kind", "vatRate" },
        new HashSet<string>(StringComparer.Ordinal) { "code" },
        new HashSet<string>(StringComparer.Ordinal) { "code" },
        Folder: "group")
    {
        ColumnWords = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["code"] = ImportWords.ProductCode,
            ["name"] = ImportWords.ProductName,
            ["article"] = ["Article number", "Артикул товара", "Nr katalogowy"],
            ["group"] =
            [
                "Qrupu", "Qrup adı", "Qrupun adı", "Məhsul qrupu", "Məhsulun qrupu", "Mal qrupu", "Malın qrupu", "Kateqoriya",
                "Product group", "Group name", "Category",
                "Група товарів", "Назва групи", "Категорія", "Группа", "Название группы", "Группа товаров", "Категория",
                "Grupa towarowa", "Nazwa grupy", "Kategoria",
            ],
            ["unit"] = ImportWords.Unit,
            [KeptBySeries] =
            [
                "Seriya uçotu", "Seriya ilə uçot", "Seriyalar üzrə uçot", "Series tracking", "Tracked by series", "Batch tracking",
                "Облік по серіях", "Ведеться за серіями", "Учет по сериям", "Учёт по сериям", "Ведется по сериям",
                "Ewidencja według serii", "Według serii",
            ],
        },
        FileOnly =
        [
            new JsonObject
            {
                ["name"] = KeptBySeries,
                ["type"] = "boolean",
                ["label"] = new JsonObject
                {
                    ["en"] = "Kept by series",
                    ["az"] = "Seriya üzrə uçot",
                    ["uk"] = "Облік за серіями",
                    ["pl"] = "Prowadzony według serii",
                    ["de"] = "Nach Serien geführt",
                },
            },
        ],
        ChoiceWords = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(StringComparer.Ordinal)
        {
            ["unit"] = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["C62"] = ["əd", "ed", "eded", "pc", "pcs", "шт", "штук", "szt"],
                ["KGM"] = ["kq", "kg", "kilo", "кг", "килограмм"],
                ["GRM"] = ["qr", "g", "gr", "г", "гр", "грамм"],
                ["LTR"] = ["l", "lt", "ltr", "liter", "л", "литр"],
                ["MTR"] = ["m", "meter", "м"],
                ["MTK"] = ["m²", "m2", "kv.m", "kv. m", "sq m", "м²", "м2", "кв.м", "кв. м"],
                ["HUR"] = ["h", "hr", "час", "godz"],
                ["DAY"] = ["дн", "dn"],
                ["SET"] = ["dəst", "dest", "komplekt", "kompl", "компл", "комплект", "kpl"],
                ["KMT"] = ["km", "км", "километр"],
                ["XBX"] = ["box", "qutu", "qut", "bx", "boxes", "кор", "короб", "pud"],
                ["XPK"] = ["pack", "paket", "pck", "pkt", "pk", "packet", "package", "уп", "упак", "упаков", "пачка", "пакет", "op", "opak"],
                ["XRO"] = ["roll", "rolls", "rul", "rulon", "рул", "рулон", "rol", "rolka"],
            },
        },
    };

    private static readonly string[] TaxIdWords =
        ["VOEN", "Vergi nömrəsi", "Tax number", "ЄДРПОУ", "РНОКПП", "Податковий номер", "ИНН"];

    private static readonly string[] EmailWords = ["E-mail", "Elektron poçt", "Mail", "Ел. пошта", "Электронная почта", "Эл. почта"];

    private static readonly string[] PhoneWords =
        ["Telefonu", "Telefon nömrəsi", "Tel", "Mobil", "Phone number", "Тел", "Номер телефону", "Номер телефона", "Nr telefonu"];

    private static readonly ImportProfile Customer = new(
        "customer",
        "taxId",
        new HashSet<string>(StringComparer.Ordinal) { "group", "isActive", "creditLimit" },
        new HashSet<string>(StringComparer.Ordinal) { "country", "kind" },
        new HashSet<string>(StringComparer.Ordinal) { "taxId" },
        new HashSet<string>(StringComparer.Ordinal))
    {
        ColumnWords = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["name"] =
            [
                "Adı", "Alıcı", "Alıcının adı", "Müştəri", "Müştərinin adı", "Müştəri adı",
                "Customer", "Customer name", "Buyer",
                "Покупець", "Клієнт", "Контрагент", "Найменування", "Покупатель", "Клиент", "Наименование", "Название",
                "Klient", "Nabywca", "Kontrahent", "Nazwa klienta",
            ],
            ["taxId"] = TaxIdWords,
            ["email"] = EmailWords,
            ["phone"] = PhoneWords,
        },
    };

    private static readonly ImportProfile Supplier = new(
        "supplier",
        "taxId",
        new HashSet<string>(StringComparer.Ordinal) { "group", "isActive" },
        new HashSet<string>(StringComparer.Ordinal) { "country", "kind" },
        new HashSet<string>(StringComparer.Ordinal) { "taxId" },
        new HashSet<string>(StringComparer.Ordinal))
    {
        ColumnWords = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["name"] =
            [
                "Adı", "Təchizatçı", "Təchizatçının adı", "Təchizatçı adı", "Malsatan", "Malsatanın adı", "Kontragent",
                "Supplier", "Supplier name", "Vendor", "Vendor name",
                "Постачальник", "Продавець", "Контрагент", "Найменування",
                "Поставщик", "Продавец", "Наименование", "Название",
                "Dostawca", "Sprzedawca", "Kontrahent", "Nazwa dostawcy",
            ],
            ["taxId"] = TaxIdWords,
            ["email"] = EmailWords,
            ["phone"] = PhoneWords,
        },
    };

    /// <summary>The profile of an entity that can be loaded from a file; null for every other name.</summary>
    public static ImportProfile? Find(string entity) => entity switch
    {
        "product" => Product,
        "customer" => Customer,
        "supplier" => Supplier,
        _ => null,
    };

    /// <summary>A copy of <paramref name="definition"/> in which every <see cref="Needed"/> field is required, with the <see cref="FileOnly"/> ones last.</summary>
    public JsonObject Require(JsonObject definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var copy = (JsonObject)definition.DeepClone();
        foreach (var field in copy["fields"]!.AsArray().OfType<JsonObject>().Where(field => Needed.Contains(field["name"]!.GetValue<string>())))
        {
            field["required"] = true;
        }

        foreach (var field in FileOnly)
        {
            copy["fields"]!.AsArray().Add(field.DeepClone());
        }

        return copy;
    }
}
