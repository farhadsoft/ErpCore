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
        return Read(() => FirstRow(content, isCsv: true, limits));
    }

    public static Result<ImportSheet> ReadXlsx(byte[] content, ImportLimits limits)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(limits);
        return Read(() => FirstRow(content, isCsv: false, limits));
    }

    /// <summary>
    /// Reads a file whose column names may stand below a title (ERPCO-995): in the row <paramref name="choice"/> names, or in the one
    /// found among the first ten. <paramref name="isColumn"/> says whether a cell is a column name the load knows.
    /// </summary>
    public static Result<ImportSheet> ReadTable(
        byte[] content, bool isCsv, ImportLimits limits, ImportChoice choice, Func<ImportCell, bool> isColumn)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(isColumn);
        return Read(() => ImportTable.Of(Rows(content, isCsv, limits, rowsAbove: ImportTable.FirstRows), limits, choice, isColumn));
    }

    private static ImportSheet FirstRow(byte[] content, bool isCsv, ImportLimits limits)
    {
        var rows = Rows(content, isCsv, limits, rowsAbove: 0);
        return rows is [{ Number: 1 } header, ..]
            ? new ImportSheet(header.Cells, [.. rows.Skip(1)])
            : throw new ImportRefusedException(new Error("metadata.import_file_empty", "The first row of the file must hold the column names."));
    }

    private static IReadOnlyList<ImportRow> Rows(byte[] content, bool isCsv, ImportLimits limits, int rowsAbove)
    {
        var builder = new ImportSheetBuilder(limits, rowsAbove);
        if (isCsv)
        {
            CsvReader.Read(content, limits, builder, byFirstLine: rowsAbove == 0);
        }
        else
        {
            XlsxReader.Read(content, limits, builder);
        }

        return builder.Rows;
    }

    private static Result<ImportSheet> Read(Func<ImportSheet> read)
    {
        try
        {
            return Result.Success(read());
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

/// <summary>
/// Collects the rows of one file that hold something, and stops at the first bound that is passed, before the rest of the file is read.
/// <paramref name="rowsAbove"/> is how many more rows than the bound there may be before the header is known.
/// </summary>
internal sealed class ImportSheetBuilder(ImportLimits limits, int rowsAbove)
{
    private readonly List<ImportRow> _rows = [];

    private int _below;

    public IReadOnlyList<ImportRow> Rows => _rows;

    public static ImportRefusedException TooManyRows(ImportLimits limits) =>
        ImportRefusedException.Limit($"A file may have at most {limits.Rows} rows below the header.", "rows", limits.Rows);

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
        if (cells.All(cell => cell.IsEmpty))
        {
            return;
        }

        if (number > 1 && ++_below > limits.Rows + rowsAbove)
        {
            throw TooManyRows(limits);
        }

        _rows.Add(new ImportRow(number, cells));
    }
}
