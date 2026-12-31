using System.Globalization;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application.DebtFile;

/// <summary>
/// The columns of a file of old debts and what its cells say, before the company's customers are looked at. A header is a column's name
/// or its label in any interface language, or what other programs usually call it. A word for a balance that can go both ways, such as
/// "Saldo", is not taken for the debt.
/// </summary>
internal static partial class DebtFileReader
{
    public const string Customer = "customer";

    public const string Supplier = "supplier";

    public const string TaxId = "taxId";

    public const string Amount = "amount";

    public const string Number = "number";

    public const string DocumentDate = "documentDate";

    public const string DueDate = "dueDate";

    /// <summary>The largest upload; <see cref="Limits"/> bounds what it unpacks to.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>What one file may hold; the template and the refusal of a larger file name the same bounds.</summary>
    public static readonly ImportLimits Limits = new(
        Rows: OldDebtRules.MaxFileLines,
        Columns: 30,
        CellLength: 1_000,
        ZipEntries: 200,
        UnpackedBytes: 5 * 1024 * 1024);

    private static readonly string[] DateForms = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy"];

    private static readonly ImportName TaxIdColumn =
        Column(TaxId, "Tax ID", "VÖEN", "Податковий номер", "NIP", [
            "VOEN", "Müştərinin VÖEN-i", "Alıcının VÖEN-i", "Təchizatçının VÖEN-i",
            "ЄДРПОУ", "РНОКПП", "Код ЄДРПОУ", "ЄДРПОУ / РНОКПП", "Податковий номер (ЄДРПОУ / РНОКПП)", "ІПН", "ИНН", "Tax number",
        ]);

    private static readonly IReadOnlyList<ImportName> CustomerColumns =
    [
        Column(Customer, "Customer", "Müştəri", "Клієнт", "Klient", [
            "Müştərinin adı", "Müştəri adı", "Alıcı", "Alıcının adı", "Kontragent", "Kontragentin adı", "Ad", "Adı",
            "Customer name", "Buyer", "Name",
            "Покупець", "Покупатель", "Контрагент", "Клиент", "Назва клієнта", "Назва", "Наименование",
            "Nabywca", "Kontrahent", "Nazwa klienta", "Nazwa",
        ]),
        TaxIdColumn,
        Column(Amount, "Amount", "Məbləğ", "Сума", "Kwota", [
            "Borc", "Borcu", "Qalıq borc", "Borc qalığı", "Borcun məbləği", "Borc məbləği", "Debitor borc", "Debt", "Unpaid amount",
            "Борг", "Сума боргу", "Залишок боргу", "Заборгованість", "Сумма", "Долг", "Сумма долга", "Остаток долга", "Задолженность",
            "Dług", "Kwota długu", "Należność",
        ]),
        Column(Number, "Number", "Nömrə", "Номер", "Numer", [
            "Sənədin nömrəsi", "Sənəd nömrəsi", "Qaimənin nömrəsi", "Qaimə nömrəsi", "Fakturanın nömrəsi", "Document number", "Invoice number",
            "Номер документа", "Номер накладної", "Номер накладной", "Numer dokumentu", "Numer faktury",
        ]),
        Column(DocumentDate, "Date", "Tarix", "Дата", "Data", [
            "Sənədin tarixi", "Sənəd tarixi", "Qaimənin tarixi", "Document date", "Invoice date", "Дата документа", "Data dokumentu",
        ]),
        Column(DueDate, "Due date", "Ödəniş müddəti", "Термін оплати", "Termin płatności", [
            "Ödəniş tarixi", "Son ödəniş tarixi", "Ödəmə müddəti", "Строк оплати", "Срок оплаты",
        ]),
    ];

    private static readonly IReadOnlyList<ImportName> SupplierColumns =
    [
        Column(Supplier, "Supplier", "Təchizatçı", "Постачальник", "Dostawca", [
            "Təchizatçının adı", "Təchizatçı adı", "Malsatan", "Satıcı", "Kontragent", "Kontragentin adı", "Ad", "Adı",
            "Supplier name", "Vendor", "Name",
            "Поставщик", "Продавець", "Контрагент", "Назва постачальника", "Назва", "Наименование",
            "Kontrahent", "Nazwa dostawcy", "Nazwa",
        ]),
        TaxIdColumn,
        Column(Amount, "Amount", "Məbləğ", "Сума", "Kwota", [
            "Borc", "Borcumuz", "Qalıq borc", "Borc qalığı", "Borcun məbləği", "Borc məbləği", "Kreditor borc", "Debt", "Unpaid amount",
            "Борг", "Сума боргу", "Залишок боргу", "Заборгованість", "Сумма", "Долг", "Сумма долга", "Остаток долга", "Задолженность",
            "Dług", "Kwota długu", "Zobowiązanie",
        ]),

        // Read so that a file of documents is taken as it is; a supplier has one total, so they are not kept and the check says so.
        .. CustomerColumns.Skip(3),
    ];

    /// <summary>The column that names whose debt it is.</summary>
    public static string PartyColumn(PartyRole role) => role == PartyRole.Customer ? Customer : Supplier;

    /// <summary>
    /// The tax ID a number may have been before the spreadsheet took its zeros, one for each length the tax IDs of the company's country
    /// have; nothing where a number cannot have lost any.
    /// </summary>
    public static IEnumerable<string> WithLostZeros(string taxId, string country)
    {
        ArgumentNullException.ThrowIfNull(taxId);
        int[] lengths = country switch
        {
            "AZ" or "PL" => [10],
            "UA" => [8, 10],
            "DE" => [9],
            _ => [],
        };
        return lengths.Where(length => length > taxId.Length).Select(length => taxId.PadLeft(length, '0'));
    }

    /// <summary>The columns in the order of the template.</summary>
    public static IReadOnlyList<ImportName> Columns(PartyRole role) => role == PartyRole.Customer ? CustomerColumns : SupplierColumns;

    /// <summary>The rows, or the refusal of the header, which names every wrong column.</summary>
    public static Result<IReadOnlyList<DebtFileRow>> Read(ImportSheet sheet, PartyRole role)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var columns = Bind(sheet.Header, role);
        return columns.IsFailure
            ? Result.Failure<IReadOnlyList<DebtFileRow>>(columns.Error!)
            : Result.Success<IReadOnlyList<DebtFileRow>>([.. sheet.Rows.Select(row => Read(row, columns.Value, role))]);
    }

    /// <summary>
    /// The column every cell belongs to, or a refusal that names every wrong header: a column that is guessed or dropped would load a file
    /// that says something else. A column without a header stays null; a row that has a value there is refused for it.
    /// </summary>
    private static Result<IReadOnlyList<string?>> Bind(IReadOnlyList<ImportCell> header, PartyRole role)
    {
        var known = Columns(role);
        var columns = new List<string?>();
        var problems = new List<ImportHeaderProblem>();
        foreach (var (index, cell) in header.Index())
        {
            columns.Add(null);
            if (cell.IsEmpty)
            {
                continue;
            }

            var found = cell.Text.Length == 0 ? [] : ImportName.Find(cell.Text, known);
            var name = found.Count == 1 ? found[0] : null;
            var problem = found.Count switch
            {
                0 => "unknown",
                > 1 => "ambiguous",
                _ => columns.Contains(name) ? "repeated" : null,
            };
            if (problem is null)
            {
                columns[index] = name;
            }
            else
            {
                problems.Add(new ImportHeaderProblem(index + 1, cell.Text, name, problem));
            }
        }

        // A tax id names a customer as well as the name does.
        if (!columns.Contains(PartyColumn(role)) && !columns.Contains(TaxId))
        {
            problems.Add(new ImportHeaderProblem(null, null, PartyColumn(role), "missing"));
        }

        if (!columns.Contains(Amount))
        {
            problems.Add(new ImportHeaderProblem(null, null, Amount, "missing"));
        }

        return problems.Count == 0
            ? Result.Success<IReadOnlyList<string?>>(columns)
            : Result.Failure<IReadOnlyList<string?>>(ImportHeaderProblem.Refusal(problems));
    }

    private static DebtFileRow Read(ImportRow cells, IReadOnlyList<string?> columns, PartyRole role)
    {
        var row = new DebtFileRow(cells.Number);
        for (var index = 0; index < Math.Max(cells.Cells.Count, columns.Count); index++)
        {
            var cell = cells[index];
            if (cell.IsEmpty)
            {
                continue;
            }

            switch (index < columns.Count ? columns[index] : null)
            {
                case Customer or Supplier:
                    row.Name = TextOf(row, PartyColumn(role), index, cell);
                    break;
                case TaxId:
                    row.TaxId = CodeOf(row, TaxId, index, cell) is { } taxId && !IsDash(taxId) ? taxId : null;
                    row.IsTaxIdNumber = row.TaxId is not null && cell.Kind == ImportCellKind.Number;
                    break;
                case Amount:
                    row.Amount = AmountOf(row, index, cell);
                    break;
                case Number or DocumentDate or DueDate when role == PartyRole.Supplier:
                    row.NamesDocument = true;
                    break;
                case Number:
                    row.NamesDocument = true;
                    row.DebtNumber = CodeOf(row, Number, index, cell);
                    break;
                case DocumentDate:
                    row.NamesDocument = true;
                    row.DocumentDate = DateOf(row, DocumentDate, index, cell);
                    break;
                case DueDate:
                    row.DueDate = DateOf(row, DueDate, index, cell);
                    break;
                case null:
                    row.Errors.Add(At(null, index, ImportCellRules.WithoutHeader, cell));
                    break;
            }
        }

        return row;
    }

    /// <summary>A dash or a dot stands for "none" in lists of other programs, and a spreadsheet makes a long dash of it.</summary>
    private static bool IsDash(string text) =>
        text.All(character => char.IsWhiteSpace(character) || character is '-' or '.' or '\u2013' or '\u2014');

    /// <summary>The text of a cell that holds one; a number is refused, because the spreadsheet may have changed it.</summary>
    private static string? TextOf(DebtFileRow row, string field, int index, ImportCell cell) =>
        Taken(row, field, index, cell, cell.Kind == ImportCellKind.Text ? cell.Text : null);

    /// <summary>A tax ID or a document number, which a spreadsheet makes a number of: the digits of a whole number are taken.</summary>
    private static string? CodeOf(DebtFileRow row, string field, int index, ImportCell cell) =>
        Taken(row, field, index, cell, ImportCellRules.CodeText(cell));

    private static string? Taken(DebtFileRow row, string field, int index, ImportCell cell, string? text)
    {
        var problem = ImportCellRules.Unreadable(cell) ?? (text is null ? ImportCellRules.NotText : null);
        if (problem is null)
        {
            return text;
        }

        row.Errors.Add(At(field, index, problem, cell));
        return null;
    }

    /// <summary>
    /// "1.250" and "1,250": 1250 to whoever leaves out the decimals of 1.250,00 or 1,250.00, one and a quarter as a plain decimal.
    /// </summary>
    [GeneratedRegex(@"^\+?[1-9][0-9]{0,2}[.,][0-9]{3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex OneMarkThreeDigits();

    /// <summary>Such an amount is not guessed (decision 217): refused with what to write in its place.</summary>
    private static DebtRowError AmountWithOneMark(int index, ImportCell cell)
    {
        var digits = cell.Text.TrimStart('+');
        var whole = string.Concat(digits.Where(char.IsAsciiDigit));
        var fraction = decimal.Parse(digits.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

        // Where the third digit is not 0, the fraction is no amount of money and is not offered.
        IReadOnlyList<string> meant = decimal.Round(fraction, 2) == fraction
            ? [whole, fraction.ToString("0.##", CultureInfo.InvariantCulture)]
            : [whole];
        var write = meant.Count == 2 ? $"{meant[0]} or {meant[1]}" : $"{meant[0]}, or an amount with at most two decimals";
        var problem = new Error(
            "payments.opening_row_amount_mark",
            $"\"{cell.Text}\" has one point or comma and three digits after it: a thousand or a fraction, so it is not guessed. Write {write}.");
        return At(Amount, index, problem, cell) with { Meant = meant };
    }

    private static decimal AmountOf(DebtFileRow row, int index, ImportCell cell)
    {
        var problem = ImportCellRules.Unreadable(cell);

        // Text only: a number cell of a workbook says one value, whatever it looks like.
        if (problem is null && cell.Kind == ImportCellKind.Text && OneMarkThreeDigits().IsMatch(cell.Text))
        {
            row.Errors.Add(AmountWithOneMark(index, cell));
            return 0m;
        }

        var written = 0m;
        if (problem is null
            && (cell.Kind is not (ImportCellKind.Text or ImportCellKind.Number)
                || !DecimalText.TryParse(ImportCellRules.DecimalPoint(cell.Text), out written)))
        {
            problem = new Error("payments.opening_row_amount", "The cell does not hold an amount. Write a number, like 250.40.");
        }

        if (problem is null && written < 0m)
        {
            problem = new Error(
                "payments.opening_row_negative",
                "The amount is below zero, so it is not a debt. Take the row out; what is owed the other way is entered by hand.");
        }

        if (problem is null && written != 0m && !MoneyAmounts.IsAmount(written))
        {
            problem = new Error("payments.amount_invalid", "An amount has at most two decimals and fits the books.");
        }

        if (problem is null)
        {
            return written;
        }

        row.Errors.Add(At(Amount, index, problem, cell));
        return 0m;
    }

    private static DateOnly? DateOf(DebtFileRow row, string field, int index, ImportCell cell)
    {
        // Other programs write the time beside the date, "15.11.2025 0:00:00", and a cell of a workbook may hold one: only the day is kept.
        var problem = ImportCellRules.Unreadable(cell);
        var parts = cell.Text.Trim().Split([' ', 'T'], 2);
        if (problem is null
            && cell.Kind is ImportCellKind.Text or ImportCellKind.Date
            && DateOnly.TryParseExact(parts[0], DateForms, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            && (parts.Length == 1 || TimeOnly.TryParseExact(parts[1], ["H:mm", "H:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
        {
            return date;
        }

        // 03/04/2025 is two days, and the file does not say which.
        row.Errors.Add(At(
            field, index, problem ?? new Error("payments.opening_row_date", "Write the date as 2025-12-31 or 31.12.2025."), cell));
        return null;
    }

    private static DebtRowError At(string? field, int index, Error problem, ImportCell cell) =>
        new(field, index + 1, problem.Code, problem.Message, Typed: ImportCellRules.Typed(cell.Text));

    private static ImportName Column(string name, string en, string az, string uk, string pl, IReadOnlyList<string> others) =>
        new(name, new Dictionary<string, string>(StringComparer.Ordinal) { ["en"] = en, ["az"] = az, ["uk"] = uk, ["pl"] = pl })
        {
            Others = others,
        };
}
