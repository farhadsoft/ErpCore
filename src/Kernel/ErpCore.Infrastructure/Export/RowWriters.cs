using System.Text;

namespace ErpCore.Infrastructure.Export;

/// <summary>Takes a file's rows in batches and keeps none of them (ERPCO-741).</summary>
internal interface IRowWriter : IDisposable
{
    void Write(IReadOnlyList<IReadOnlyList<ExportCell>> rows);

    /// <summary>Finishes the file; without it the stream does not hold a whole one.</summary>
    void Complete();
}

/// <summary>The CSV of <see cref="CsvWriter"/> written batch by batch: the same BOM, header and cells.</summary>
internal sealed class CsvRowWriter : IRowWriter
{
    private readonly Stream _target;
    private readonly char _separator;
    private readonly bool _excelEu;

    public CsvRowWriter(Stream target, IReadOnlyList<ExportColumn> columns, bool excelEu)
    {
        _target = target;
        _excelEu = excelEu;
        _separator = CsvWriter.Separator(excelEu);
        var header = new StringBuilder();
        CsvWriter.Header(header, columns, _separator);
        _target.Write(CsvWriter.Bom);
        Send(header);
    }

    public void Write(IReadOnlyList<IReadOnlyList<ExportCell>> rows)
    {
        var text = new StringBuilder();
        foreach (var row in rows)
        {
            CsvWriter.Row(text, row, _separator, _excelEu);
        }

        Send(text);
    }

    public void Complete() => _target.Flush();

    public void Dispose()
    {
        // The stream belongs to the caller.
    }

    private void Send(StringBuilder text) => _target.Write(Encoding.UTF8.GetBytes(text.ToString()));
}
