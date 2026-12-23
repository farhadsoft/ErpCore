using System.Globalization;
using System.IO.Compression;
using System.IO.Packaging;
using System.Text;
using System.Xml;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// The first sheet of an XLSX. The file is a zip, so <see cref="CheckZip"/> unpacks every entry through a counter before a part is
/// parsed. The sizes written in the zip are the sender's word: one that is too small cuts the part off, for the counter and for the
/// parser alike, and the parser then finds it damaged. A workbook with macros or with links to other files is refused.
/// <para>
/// The parts are streamed and no workbook is built from them. A few bytes can name a million cells (the range of an array formula, of a
/// hyperlink, of a merged area), and a spreadsheet library makes every one of them; here the work follows the bytes of the file, which
/// are bounded. Nothing is calculated: a formula cell is reported as one.
/// </para>
/// </summary>
internal static class XlsxReader
{
    private const int LastRow = 1_048_576;

    private const int LastColumn = 16_384;

    public static ImportSheet Read(byte[] content, ImportLimits limits)
    {
        CheckZip(content, limits);

        using var stream = new MemoryStream(content, writable: false);
        using var package = Package.Open(stream, FileMode.Open, FileAccess.Read);
        var workbook = Target(package, null, package.GetRelationships(), "officeDocument") ?? throw Damaged();
        var relationships = workbook.GetRelationships().ToDictionary(relationship => relationship.Id, StringComparer.Ordinal);

        var (sheet, from1904) = FirstSheet(package, workbook, relationships);
        var strings = Strings(Target(package, workbook, relationships.Values, "sharedStrings"));
        var dates = DateStyles(Target(package, workbook, relationships.Values, "styles"));
        return Sheet(sheet, new CellValues(strings, dates, from1904), limits);
    }

    private static ImportSheet Sheet(PackagePart part, CellValues values, ImportLimits limits)
    {
        using var xml = Open(part);
        var builder = new ImportSheetBuilder(limits);
        while (xml.LocalName != "sheetData" || xml.NodeType != XmlNodeType.Element)
        {
            if (!xml.Read())
            {
                return builder.Build();
            }
        }

        // The last row an array formula or a data table fills, by column: only its first cell holds the formula.
        var filledTo = new int[limits.Columns + 1];
        var number = 0;
        foreach (var _ in Children(xml, "row"))
        {
            number = xml.GetAttribute("r") is { } written ? After(number, Whole(written), LastRow) : After(number, number + 1, LastRow);
            builder.Add(number, Row(xml, number, values, builder, filledTo));
        }

        return builder.Build();
    }

    private static List<ImportCell> Row(XmlReader xml, int number, CellValues values, ImportSheetBuilder builder, int[] filledTo)
    {
        var cells = new List<ImportCell>();
        var column = 0;
        foreach (var _ in Children(xml, "c"))
        {
            column = After(column, xml.GetAttribute("r") is { } address ? Address(address).Column : column + 1, LastColumn);
            var value = Cell(xml, values, builder, filledTo);
            if (column < filledTo.Length && filledTo[column] >= number)
            {
                value = new ImportCell(ImportCellKind.Formula, string.Empty);
            }

            if (value.IsEmpty)
            {
                continue;
            }

            builder.CheckColumn(column);
            while (cells.Count < column - 1)
            {
                cells.Add(ImportCell.Empty);
            }

            cells.Add(value);
        }

        return cells;
    }

    private static ImportCell Cell(XmlReader xml, CellValues values, ImportSheetBuilder builder, int[] filledTo)
    {
        var type = xml.GetAttribute("t");
        var style = xml.GetAttribute("s");
        string? text = null;
        var formula = false;
        foreach (var name in Children(xml))
        {
            switch (name)
            {
                case "f":
                    formula = true;
                    if (xml.GetAttribute("t") is "array" or "dataTable" && xml.GetAttribute("ref") is { } range)
                    {
                        Fill(filledTo, range);
                    }

                    break;
                case "v":
                    text = Content(xml);
                    break;
                case "is":
                    text = Text(xml);
                    break;
            }
        }

        return formula
            ? new ImportCell(ImportCellKind.Formula, string.Empty)
            : string.IsNullOrEmpty(text) ? ImportCell.Empty : values.Read(builder, type, style, text);
    }

    private static void Fill(int[] filledTo, string range)
    {
        var corners = range.Split(':');
        var (first, last) = (Address(corners[0]), Address(corners[^1]));
        for (var column = first.Column; column <= Math.Min(last.Column, filledTo.Length - 1); column++)
        {
            filledTo[column] = Math.Max(filledTo[column], last.Row);
        }
    }

    /// <summary>The first worksheet in the order of the tabs, whatever its part is called, and whether days are counted from 1904.</summary>
    private static (PackagePart Sheet, bool From1904) FirstSheet(
        Package package,
        PackagePart workbook,
        Dictionary<string, PackageRelationship> relationships)
    {
        using var xml = Open(workbook);
        var from1904 = false;
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (xml.LocalName == "workbookPr")
            {
                from1904 = xml.GetAttribute("date1904") is "1" or "true";
            }
            else if (xml.LocalName == "sheet"
                && SheetId(xml) is { } id
                && relationships.TryGetValue(id, out var relationship)
                && Target(package, workbook, [relationship], "worksheet") is { } sheet)
            {
                return (sheet, from1904);
            }
        }

        throw Damaged();
    }

    /// <summary>The <c>r:id</c> of a sheet; its namespace is not the same in the two forms of the format.</summary>
    private static string? SheetId(XmlReader xml)
    {
        string? id = null;
        while (xml.MoveToNextAttribute())
        {
            if (xml.LocalName == "id" && xml.NamespaceURI.EndsWith("/relationships", StringComparison.Ordinal))
            {
                id = xml.Value;
            }
        }

        xml.MoveToElement();
        return id;
    }

    private static List<string> Strings(PackagePart? part)
    {
        var strings = new List<string>();
        if (part is null)
        {
            return strings;
        }

        using var xml = Open(part);
        xml.MoveToContent();
        foreach (var _ in Children(xml, "si"))
        {
            // Trimmed once: any number of cells can name the same string.
            strings.Add(Text(xml).Trim());
        }

        return strings;
    }

    /// <summary>For each cell style, whether it shows a number as a date or a time.</summary>
    private static List<bool> DateStyles(PackagePart? part)
    {
        var styles = new List<bool>();
        if (part is null)
        {
            return styles;
        }

        var formats = new Dictionary<int, bool>();
        using var xml = Open(part);
        xml.MoveToContent();
        foreach (var section in Children(xml))
        {
            if (section == "numFmts")
            {
                foreach (var _ in Children(xml, "numFmt"))
                {
                    formats[Whole(xml.GetAttribute("numFmtId"))] = IsDateFormat(xml.GetAttribute("formatCode") ?? string.Empty);
                }
            }
            else if (section == "cellXfs")
            {
                foreach (var _ in Children(xml, "xf"))
                {
                    var format = xml.GetAttribute("numFmtId") is { } id ? Whole(id) : 0;
                    styles.Add(formats.TryGetValue(format, out var isDate)
                        ? isDate
                        : format is (>= 14 and <= 22) or (>= 27 and <= 36) or (>= 45 and <= 47) or (>= 50 and <= 58));
                }
            }
        }

        return styles;
    }

    /// <summary>A format code with a day, month, year, hour, minute or second in it, outside its literal text, colours and currencies.</summary>
    private static bool IsDateFormat(string code)
    {
        for (var index = 0; index < code.Length; index++)
        {
            switch (code[index])
            {
                case '\\' or '_' or '*':
                    index++;
                    break;
                case '"':
                    index = End(code, '"', index);
                    break;
                case '[':
                    var end = End(code, ']', index);
                    if (end > index + 1 && code[(index + 1)..Math.Min(end, code.Length)].All(letter => letter is 'h' or 'H' or 'm' or 'M' or 's' or 'S'))
                    {
                        return true;
                    }

                    index = end;
                    break;
                case 'd' or 'D' or 'm' or 'M' or 'y' or 'Y' or 'h' or 'H' or 's' or 'S':
                    return true;
            }
        }

        return false;
    }

    private static int End(string code, char closing, int start) =>
        code.IndexOf(closing, start + 1) is var end and >= 0 ? end : code.Length;

    /// <summary>The text of a string item: all its runs, without the reading aid (<c>rPh</c>) of East Asian text.</summary>
    private static string Text(XmlReader xml)
    {
        var text = new StringBuilder();
        foreach (var name in Children(xml))
        {
            if (name == "t")
            {
                text.Append(Content(xml));
            }
            else if (name == "r")
            {
                foreach (var _ in Children(xml, "t"))
                {
                    text.Append(Content(xml));
                }
            }
        }

        // A character XML cannot hold is written as _x000D_.
        return XmlConvert.DecodeName(text.ToString()) ?? string.Empty;
    }

    /// <summary>The text inside the current element; the reader ends on its last node.</summary>
    private static string Content(XmlReader xml)
    {
        if (xml.IsEmptyElement)
        {
            return string.Empty;
        }

        var depth = xml.Depth;
        var text = new StringBuilder();
        while (xml.Read() && xml.Depth > depth)
        {
            if (xml.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)
            {
                text.Append(xml.Value);
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// The elements directly inside the current one, by name, with the reader on each in turn. What the caller leaves unread of one is
    /// passed over; at the end the reader is on the closing tag.
    /// </summary>
    private static IEnumerable<string> Children(XmlReader xml, string? only = null)
    {
        if (xml.IsEmptyElement)
        {
            yield break;
        }

        var depth = xml.Depth + 1;
        while (xml.Read() && xml.Depth >= depth)
        {
            if (xml.NodeType == XmlNodeType.Element && xml.Depth == depth && (only is null || xml.LocalName == only))
            {
                yield return xml.LocalName;
            }
        }
    }

    private static PackagePart? Target(Package package, PackagePart? source, IEnumerable<PackageRelationship> relationships, string type)
    {
        var relationship = relationships.FirstOrDefault(candidate =>
            candidate.TargetMode == TargetMode.Internal
            && candidate.RelationshipType.EndsWith("/" + type, StringComparison.Ordinal));
        return relationship is null
            ? null
            : package.GetPart(PackUriHelper.ResolvePartUri(source?.Uri ?? new Uri("/", UriKind.Relative), relationship.TargetUri));
    }

    private static XmlReader Open(PackagePart part) =>
        XmlReader.Create(
            part.GetStream(FileMode.Open, FileAccess.Read),
            new XmlReaderSettings { CloseInput = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });

    /// <summary>A row or a column that follows the one before it; a file that goes back or past the last one is damaged.</summary>
    private static int After(int previous, int next, int last) => next > previous && next <= last ? next : throw Damaged();

    private static (int Column, int Row) Address(string text)
    {
        var letters = 0;
        var column = 0;
        while (letters < text.Length && letters < 3 && char.IsAsciiLetterUpper(text[letters]))
        {
            column = (column * 26) + text[letters++] - 'A' + 1;
        }

        var row = Whole(text[letters..]);
        return column is >= 1 and <= LastColumn && row is >= 1 and <= LastRow ? (column, row) : throw Damaged();
    }

    private static int Whole(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : throw Damaged();

    private static InvalidDataException Damaged() => new("The workbook is damaged.");

    /// <summary>What the written value of a cell means, given its type and its style.</summary>
    private sealed class CellValues(List<string> strings, List<bool> dates, bool from1904)
    {
        /// <summary>The first day after 29 February 1900, which the format counts and the calendar never had.</summary>
        private const double AfterFalseLeapDay = 61;

        private const double DaysTo1904 = 1_462;

        public ImportCell Read(ImportSheetBuilder builder, string? type, string? style, string text) => type switch
        {
            "s" => Whole(text) is var index && index < strings.Count
                ? builder.Cell(ImportCellKind.Text, strings[index])
                : throw Damaged(),
            "str" or "inlineStr" => builder.Cell(ImportCellKind.Text, text),
            "b" => new ImportCell(ImportCellKind.Boolean, text.Trim() is "1" or "true" ? "true" : "false"),
            "e" => new ImportCell(ImportCellKind.Error, string.Empty),
            "d" => new ImportCell(ImportCellKind.Date, Date(DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind))),
            _ => Numeric(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture), style),
        };

        private ImportCell Numeric(double value, string? style)
        {
            var index = style is null ? 0 : Whole(style);
            if (index >= dates.Count || !dates[index])
            {
                return new ImportCell(ImportCellKind.Number, Number(value));
            }

            // A time without a day.
            if (value is >= 0 and < 1)
            {
                return new ImportCell(ImportCellKind.Date, DateTime.FromOADate(value).ToString("HH:mm:ss", CultureInfo.InvariantCulture));
            }

            var day = from1904 ? value + DaysTo1904 : value < AfterFalseLeapDay - 1 ? value + 1 : value;

            // A spreadsheet shows a day before its calendar, or past the year 9999, as ####.
            return day is >= 1 and < 2_958_466
                ? new ImportCell(ImportCellKind.Date, Date(DateTime.FromOADate(day)))
                : new ImportCell(ImportCellKind.Error, string.Empty);
        }
    }

    /// <summary>
    /// The number a person typed: a double holds 15 significant digits, and the conversion to decimal rounds to exactly those. One too
    /// large for a decimal stays in its round-trip form, which no number field accepts.
    /// </summary>
    private static string Number(double value) =>
        Math.Abs(value) < 1e28
            ? ((decimal)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);

    private static string Date(DateTime value) =>
        value.ToString(value.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    private static void CheckZip(byte[] content, ImportLimits limits)
    {
        using var stream = new MemoryStream(content, writable: false);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        if (archive.Entries.Count > limits.ZipEntries)
        {
            throw ImportRefusedException.Limit($"The XLSX file may hold at most {limits.ZipEntries} parts.", "parts", limits.ZipEntries);
        }

        var unpacked = 0L;
        var buffer = new byte[81_920];
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase)
                || name.Contains("externalLinks/", StringComparison.OrdinalIgnoreCase))
            {
                throw new ImportRefusedException(new Error(
                    "metadata.import_active_content",
                    "The file holds macros or links to other files. Copy the rows into a new workbook and save it as XLSX."));
            }

            using var data = entry.Open();
            int read;
            while ((read = data.Read(buffer)) > 0)
            {
                unpacked += read;
                if (unpacked > limits.UnpackedBytes)
                {
                    throw ImportRefusedException.Limit("The XLSX file is too large once unpacked.", "unpacked", limits.UnpackedBytes);
                }
            }
        }
    }
}
