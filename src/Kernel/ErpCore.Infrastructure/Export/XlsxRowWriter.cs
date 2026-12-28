using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace ErpCore.Infrastructure.Export;

/// <summary>
/// The XLSX of <see cref="XlsxWriter"/> written row by row into a stream (ERPCO-741): the same sheet name, bold frozen header, number
/// formats, text cells that stay text behind <see cref="CellSanitizer"/> and the same cell limit, without a workbook in memory, so the
/// memory used does not grow with the rows. The column widths come from the header and the first batch, the only rows known when the
/// sheet starts; a money or quantity column is never narrower than a large amount needs.
/// </summary>
internal sealed class XlsxRowWriter : IRowWriter
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Package = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Content = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    // Positions in cellXfs of styles.xml: the number styles follow, one for each count of decimals.
    private const int BoldStyle = 1;
    private const int QuotedStyle = 2;
    private const int FirstNumberStyle = 3;
    private const int MostDecimals = 10;

    // A number wider than its column shows as ##### in Excel, and a later batch may hold a longer one than the first.
    private const int LeastNumberWidth = 18;

    private readonly ZipArchive _zip;
    private readonly IReadOnlyList<ExportColumn> _columns;
    private XmlWriter? _sheet;
    private int _row;

    public XlsxRowWriter(Stream target, IReadOnlyList<ExportColumn> columns)
    {
        _zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
        _columns = columns;
    }

    public void Write(IReadOnlyList<IReadOnlyList<ExportCell>> rows)
    {
        var sheet = _sheet ?? Start(rows);
        foreach (var row in rows)
        {
            sheet.WriteStartElement("row", Main);
            sheet.WriteAttributeString("r", (++_row).ToString(CultureInfo.InvariantCulture));
            for (var index = 0; index < row.Count; index++)
            {
                Cell(sheet, index, row[index]);
            }

            sheet.WriteEndElement();
        }
    }

    public void Complete()
    {
        var sheet = _sheet ?? Start([]);
        sheet.WriteEndElement();
        sheet.WriteEndElement();
        sheet.Dispose();
        _sheet = null;

        // The fixed parts last: a zip takes one entry at a time, and the sheet is open while the rows are read.
        Part("[Content_Types].xml", $"""
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
            <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
            <Default Extension="xml" ContentType="application/xml"/>
            <Override PartName="/xl/workbook.xml" ContentType="{Content}sheet.main+xml"/>
            <Override PartName="/xl/worksheets/sheet1.xml" ContentType="{Content}worksheet+xml"/>
            <Override PartName="/xl/styles.xml" ContentType="{Content}styles+xml"/>
            </Types>
            """);
        Part("_rels/.rels", $"""
            <Relationships xmlns="{Package}">
            <Relationship Id="rId1" Type="{Office}/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """);
        Part("xl/workbook.xml", $"""
            <workbook xmlns="{Main}" xmlns:r="{Office}">
            <sheets><sheet name="Report" sheetId="1" r:id="rId1"/></sheets>
            </workbook>
            """);
        Part("xl/_rels/workbook.xml.rels", $"""
            <Relationships xmlns="{Package}">
            <Relationship Id="rId1" Type="{Office}/worksheet" Target="worksheets/sheet1.xml"/>
            <Relationship Id="rId2" Type="{Office}/styles" Target="styles.xml"/>
            </Relationships>
            """);
        Part("xl/styles.xml", Styles());
    }

    public void Dispose()
    {
        _sheet?.Dispose();
        _zip.Dispose();
    }

    private XmlWriter Start(IReadOnlyList<IReadOnlyList<ExportCell>> first)
    {
        var entry = _zip.CreateEntry("xl/worksheets/sheet1.xml", CompressionLevel.Fastest);
        var sheet = XmlWriter.Create(
            entry.Open(),
            new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize, CloseOutput = true });
        _sheet = sheet;

        sheet.WriteStartElement("worksheet", Main);
        sheet.WriteStartElement("sheetViews", Main);
        sheet.WriteStartElement("sheetView", Main);
        sheet.WriteAttributeString("workbookViewId", "0");
        sheet.WriteStartElement("pane", Main);
        sheet.WriteAttributeString("ySplit", "1");
        sheet.WriteAttributeString("topLeftCell", "A2");
        sheet.WriteAttributeString("activePane", "bottomLeft");
        sheet.WriteAttributeString("state", "frozen");
        sheet.WriteEndElement();
        sheet.WriteEndElement();
        sheet.WriteEndElement();

        if (_columns.Count > 0)
        {
            sheet.WriteStartElement("cols", Main);
            for (var index = 0; index < _columns.Count; index++)
            {
                var longest = first.Aggregate(_columns[index].Header.Length, (length, row) => Math.Max(length, Length(row[index])));
                var number = (index + 1).ToString(CultureInfo.InvariantCulture);
                sheet.WriteStartElement("col", Main);
                sheet.WriteAttributeString("min", number);
                sheet.WriteAttributeString("max", number);
                var least = _columns[index].Kind is ExportCellKind.Money or ExportCellKind.Quantity ? LeastNumberWidth : 0;
                sheet.WriteAttributeString("width", Math.Clamp(longest + 2, least, 60).ToString(CultureInfo.InvariantCulture));
                sheet.WriteAttributeString("customWidth", "1");
                sheet.WriteEndElement();
            }

            sheet.WriteEndElement();
        }

        sheet.WriteStartElement("sheetData", Main);
        sheet.WriteStartElement("row", Main);
        sheet.WriteAttributeString("r", (++_row).ToString(CultureInfo.InvariantCulture));
        for (var index = 0; index < _columns.Count; index++)
        {
            Text(sheet, index, _columns[index].Header, BoldStyle);
        }

        sheet.WriteEndElement();
        return sheet;
    }

    private static int Length(ExportCell cell) =>
        cell.Number is { } number ? number.ToString("N", CultureInfo.InvariantCulture).Length + 1 : cell.Text?.Length ?? 0;

    private void Cell(XmlWriter sheet, int index, ExportCell cell)
    {
        if (cell.Kind is ExportCellKind.Money or ExportCellKind.Quantity)
        {
            var decimals = Math.Clamp(cell.Decimals, 0, MostDecimals);
            sheet.WriteStartElement("c", Main);
            sheet.WriteAttributeString("r", Reference(index));
            sheet.WriteAttributeString("s", (FirstNumberStyle + decimals).ToString(CultureInfo.InvariantCulture));
            sheet.WriteElementString("v", Main, XlsxMoney.Number(cell.Number ?? 0m, cell.Decimals).ToString("R", CultureInfo.InvariantCulture));
            sheet.WriteEndElement();
        }
        else if (!string.IsNullOrEmpty(cell.Text))
        {
            Text(sheet, index, cell.Text, null);
        }
    }

    /// <summary>A string cell, so a leading '=' is data, not a formula; a guarded text also gets Excel's quote-prefix style.</summary>
    private void Text(XmlWriter sheet, int index, string text, int? style)
    {
        var value = CellSanitizer.Text(text);
        if (value.Length > XlsxWriter.CellLimit)
        {
            value = value[..XlsxWriter.CellLimit];
        }

        var chosen = style ?? (value.StartsWith('\'') ? QuotedStyle : null);
        sheet.WriteStartElement("c", Main);
        sheet.WriteAttributeString("r", Reference(index));
        sheet.WriteAttributeString("t", "inlineStr");
        if (chosen is { } number)
        {
            sheet.WriteAttributeString("s", number.ToString(CultureInfo.InvariantCulture));
        }

        sheet.WriteStartElement("is", Main);
        sheet.WriteStartElement("t", Main);
        sheet.WriteAttributeString("xml", "space", null, "preserve");
        sheet.WriteString(Escape(value));
        sheet.WriteEndElement();
        sheet.WriteEndElement();
        sheet.WriteEndElement();
    }

    private string Reference(int column)
    {
        var letters = string.Empty;
        for (var left = column; left >= 0; left = (left / 26) - 1)
        {
            letters = (char)('A' + (left % 26)) + letters;
        }

        return letters + _row.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A character XML cannot hold is written as Excel writes it, <c>_xHHHH_</c>, and a text that already reads like that keeps its
    /// underscore, so no comment can break the file.
    /// </summary>
    internal static string Escape(string value)
    {
        StringBuilder? escaped = null;
        for (var index = 0; index < value.Length; index++)
        {
            var current = value[index];
            var pair = char.IsHighSurrogate(current) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]);
            var code = current == '_' && LooksEscaped(value, index) ? '_'
                : !pair && !XmlConvert.IsXmlChar(current) ? current
                : (int?)null;
            if (code is { } unit)
            {
                escaped ??= new StringBuilder(value, 0, index, value.Length + 16);
                escaped.Append("_x").Append(unit.ToString("X4", CultureInfo.InvariantCulture)).Append('_');
                continue;
            }

            escaped?.Append(current);
            if (pair)
            {
                escaped?.Append(value[index + 1]);
                index++;
            }
        }

        return escaped?.ToString() ?? value;
    }

    private static bool LooksEscaped(string value, int at) =>
        at + 6 < value.Length && value[at + 1] == 'x' && value[at + 6] == '_'
        && value.Skip(at + 2).Take(4).All(char.IsAsciiHexDigit);

    private static string Styles()
    {
        var formats = new StringBuilder();
        var styles = new StringBuilder();
        for (var decimals = 0; decimals <= MostDecimals; decimals++)
        {
            var id = (164 + decimals).ToString(CultureInfo.InvariantCulture);
            var code = decimals == 0 ? "#,##0" : "#,##0." + new string('0', decimals);
            formats.Append(CultureInfo.InvariantCulture, $"<numFmt numFmtId=\"{id}\" formatCode=\"{code}\"/>");
            styles.Append(CultureInfo.InvariantCulture, $"<xf numFmtId=\"{id}\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>");
        }

        return $"""
            <styleSheet xmlns="{Main}">
            <numFmts>{formats}</numFmts>
            <fonts><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts>
            <fills><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>
            <borders><border><left/><right/><top/><bottom/><diagonal/></border></borders>
            <cellStyleXfs><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
            <cellXfs>
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
            <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" quotePrefix="1"/>
            {styles}
            </cellXfs>
            <cellStyles><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
            </styleSheet>
            """;
    }

    private void Part(string name, string xml)
    {
        using var writer = new StreamWriter(_zip.CreateEntry(name, CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
        writer.Write(xml);
    }
}
