using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// Reads an uploaded CSV or XLSX into a table of text cells. The bytes come from outside, so every bound is checked while reading, and
/// a file the parser cannot read is the caller's mistake, never an exception: a parser's message can quote the file, so only the type of
/// the exception leaves this class, in <see cref="CauseKey"/>, for the log.
/// </summary>
public static class ImportFileReader
{
    /// <summary>The extension of an unreadable-file error that holds the exception's type name. It is for the log, not for the answer.</summary>
    public const string CauseKey = "cause";

    public static Result<ImportSheet> ReadCsv(byte[] content, ImportLimits limits)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(limits);
        return Read(() => CsvReader.Read(content, limits));
    }

    public static Result<ImportSheet> ReadXlsx(byte[] content, ImportLimits limits)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(limits);
        return Read(() => XlsxReader.Read(content, limits));
    }

    private static Result<ImportSheet> Read(Func<ImportSheet> read)
    {
        try
        {
            var sheet = read();
            return sheet.Header.All(cell => cell.IsEmpty)
                ? Result.Failure<ImportSheet>(new Error("metadata.import_file_empty", "The first row of the file must hold the column names."))
                : Result.Success(sheet);
        }
        catch (ImportRefusedException refused)
        {
            return Result.Failure<ImportSheet>(refused.Error);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Result.Failure<ImportSheet>(new Error(
                "metadata.import_file_unreadable",
                "The file cannot be read. Save it again as XLSX, or as CSV UTF-8.",
                Extensions: new Dictionary<string, object?> { [CauseKey] = exception.GetType().Name }));
        }
    }
}

/// <summary>A file that breaks a rule of the import; it carries the answer.</summary>
internal sealed class ImportRefusedException(Error error) : Exception(error.Code)
{
    public Error Error { get; } = error;

    public static ImportRefusedException Limit(string message, string limit, long max) =>
        new(new Error(
            "metadata.import_limit_exceeded",
            message,
            Extensions: new Dictionary<string, object?> { ["limit"] = limit, ["max"] = max }));
}

/// <summary>Collects the rows of one file and stops at the first bound that is passed, before the rest of the file is read.</summary>
internal sealed class ImportSheetBuilder(ImportLimits limits)
{
    private readonly List<ImportRow> _rows = [];

    private IReadOnlyList<ImportCell> _header = [];

    public ImportCell Cell(ImportCellKind kind, string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length > limits.CellLength
            ? throw ImportRefusedException.Limit($"A cell may hold at most {limits.CellLength} characters.", "cell", limits.CellLength)
            : new ImportCell(kind, trimmed);
    }

    public void CheckColumn(int column)
    {
        if (column > limits.Columns)
        {
            throw ImportRefusedException.Limit($"A file may have at most {limits.Columns} columns.", "columns", limits.Columns);
        }
    }

    public void Add(int number, IReadOnlyList<ImportCell> cells)
    {
        if (number == 1)
        {
            _header = cells;
            return;
        }

        if (cells.All(cell => cell.IsEmpty))
        {
            return;
        }

        if (_rows.Count == limits.Rows)
        {
            throw ImportRefusedException.Limit($"A file may have at most {limits.Rows} rows below the header.", "rows", limits.Rows);
        }

        _rows.Add(new ImportRow(number, cells));
    }

    public ImportSheet Build() => new(_header, _rows);
}
