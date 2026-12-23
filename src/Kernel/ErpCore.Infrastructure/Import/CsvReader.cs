using System.Text;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// RFC 4180 with the two separators a spreadsheet writes, <c>,</c> and <c>;</c>, chosen by which one the header line has more of.
/// Only UTF-8: another encoding loses letters (the Azerbaijani ə first) without a trace, so it is refused rather than guessed.
/// </summary>
internal static class CsvReader
{
    public static ImportSheet Read(byte[] content, ImportLimits limits)
    {
        var text = Decode(content);
        var separator = Separator(text);
        var sheet = new ImportSheetBuilder(limits);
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

        return sheet.Build();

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

    private static char Separator(string text)
    {
        var commas = 0;
        var semicolons = 0;
        var quoted = false;
        foreach (var character in text)
        {
            if (character == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && character is '\r' or '\n')
            {
                break;
            }
            else if (!quoted && character == ',')
            {
                commas++;
            }
            else if (!quoted && character == ';')
            {
                semicolons++;
            }
        }

        return semicolons > commas ? ';' : ',';
    }
}
