using System.Text;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// RFC 4180 with the two separators a spreadsheet writes, <c>,</c> and <c>;</c>, chosen by the first line or, below a title, by the lines of the table.
/// Only UTF-8: another encoding loses letters (the Azerbaijani ə first) without a trace, so it is refused rather than guessed.
/// </summary>
internal static class CsvReader
{
    /// <summary>How many lines say which separator a table below a title has.</summary>
    private const int TableLines = 30;

    public static void Read(byte[] content, ImportLimits limits, ImportSheetBuilder sheet, bool byFirstLine)
    {
        var text = Decode(content);
        var separator = byFirstLine ? OfFirstLine(Separators(text, 1)) : OfTable(Separators(text, TableLines));
        var cells = new List<ImportCell>();
        var cell = new StringBuilder();
        var number = 1;
        var quoted = false;
        var closed = false;
        var position = 0;

        while (position < text.Length)
        {
            var current = text[position++];
            if (quoted)
            {
                if (current != '"')
                {
                    cell.Append(current);
                }
                else if (position < text.Length && text[position] == '"')
                {
                    cell.Append('"');
                    position++;
                }
                else
                {
                    quoted = false;
                    closed = true;
                }

                continue;
            }

            if (current == separator)
            {
                EndCell();
            }
            else if (current is '\r' or '\n')
            {
                if (current == '\r' && position < text.Length && text[position] == '\n')
                {
                    position++;
                }

                EndRow();
            }
            else if (closed)
            {
                // Text after a closing quote: the quotes do not pair up, so where the cells end is a guess.
                throw new FormatException("A quoted cell goes on after its closing quote.");
            }
            else if (current == '"' && cell.Length == 0)
            {
                quoted = true;
            }
            else
            {
                cell.Append(current);
            }
        }

        if (quoted)
        {
            throw new FormatException("A quoted cell is never closed.");
        }

        if (cell.Length > 0 || cells.Count > 0 || closed)
        {
            EndRow();
        }

        void EndCell()
        {
            var value = sheet.Cell(ImportCellKind.Text, cell.ToString());
            if (!value.IsEmpty)
            {
                sheet.CheckColumn(cells.Count + 1);
            }

            // Empty cells past the last allowed column (a row of separators) are not kept.
            if (cells.Count < limits.Columns)
            {
                cells.Add(value);
            }

            cell.Clear();
            closed = false;
        }

        void EndRow()
        {
            EndCell();
            sheet.Add(number++, cells.ToArray());
            cells.Clear();
        }
    }

    private static string Decode(byte[] content)
    {
        ReadOnlySpan<byte> bytes = content;
        if (bytes.StartsWith(Encoding.UTF8.Preamble))
        {
            bytes = bytes[Encoding.UTF8.Preamble.Length..];
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new ImportRefusedException(new Error(
                "metadata.import_not_utf8",
                "The CSV file is not UTF-8, so letters such as ə are lost. Save it as XLSX, or as CSV UTF-8."));
        }
    }

    /// <summary>The separator the first line has more of.</summary>
    private static char OfFirstLine(List<(int Commas, int Semicolons)> lines) =>
        lines.Count > 0 && lines[0].Semicolons > lines[0].Commas ? ';' : ',';

    /// <summary>
    /// The separator of a table that may start below a title. Every line of a table has the same number of them, while the commas of a
    /// title, of a name or of a price come as they come. As many lines each way (a title and prices with a decimal comma): the one with
    /// more on a line; where that says nothing too, the first line with either of them decides.
    /// </summary>
    private static char OfTable(IReadOnlyList<(int Commas, int Semicolons)> lines)
    {
        static (int Lines, int OnEach) Alike(IEnumerable<int> counts) =>
            counts.Where(count => count > 0).GroupBy(count => count).Select(same => (same.Count(), same.Key)).DefaultIfEmpty().Max();

        var commas = Alike(lines.Select(line => line.Commas));
        var semicolons = Alike(lines.Select(line => line.Semicolons));
        return commas == semicolons
            ? OfFirstLine([.. lines.SkipWhile(line => line.Commas == line.Semicolons)])
            : semicolons.CompareTo(commas) > 0 ? ';' : ',';
    }

    /// <summary>How many commas and semicolons each of the first lines has outside quotes.</summary>
    private static List<(int Commas, int Semicolons)> Separators(string text, int most)
    {
        var lines = new List<(int Commas, int Semicolons)>();
        var commas = 0;
        var semicolons = 0;
        var quoted = false;
        for (var position = 0; position < text.Length && lines.Count < most; position++)
        {
            var character = text[position];
            if (character == '"')
            {
                quoted = !quoted;
            }
            else if (quoted)
            {
                continue;
            }
            else if (character is '\r' or '\n')
            {
                if (character == '\r' && position + 1 < text.Length && text[position + 1] == '\n')
                {
                    position++;
                }

                lines.Add((commas, semicolons));
                (commas, semicolons) = (0, 0);
            }
            else if (character == ',')
            {
                commas++;
            }
            else if (character == ';')
            {
                semicolons++;
            }
        }

        if (lines.Count < most)
        {
            lines.Add((commas, semicolons));
        }

        return lines;
    }
}
