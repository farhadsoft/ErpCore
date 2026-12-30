using System.Globalization;
using ErpCore.Modules.Catalog.Contracts;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Shapes;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Drawing;

namespace ErpCore.Modules.Sales.Infrastructure.Pdf;

/// <summary>The seller or buyer block a document prints: what was snapshotted at posting, never the live row.</summary>
internal sealed record DocumentParty(string? Name, string? TaxId, IReadOnlyList<string> AddressLines, string? Phone = null);

/// <summary>
/// One row of the lines table, with the money the calculator derived at posting. On a price-change credit note
/// <see cref="NewUnitPrice"/> is the lowered price and <see cref="UnitPrice"/> the one it replaced.
/// </summary>
internal sealed record InvoiceLineModel(
    int LineNo,
    string ProductName,
    decimal Quantity,
    string UnitCode,
    decimal UnitPrice,
    decimal DiscountPercent,
    decimal Net,
    decimal VatPercent,
    VatCategory Category,
    decimal Vat,
    decimal Gross,
    decimal? NewUnitPrice = null,
    string? Characteristic = null);

/// <summary>One VAT rate's share of the document: the category names a rate with no tax, so PL <c>zw</c> and <c>0</c> read apart.</summary>
internal sealed record VatSummaryModel(decimal VatPercent, VatCategory Category, decimal Net, decimal Vat);

/// <summary>
/// Everything the PDF prints, taken from the invoice snapshot: the document reproduces itself even after the customer or the
/// company profile changes. The renderer parses no JSON and reads no database. <see cref="IsVatPayer"/> is the status stored on the
/// document, never today's: false prints no VAT at all (GH #89).
/// </summary>
internal sealed record InvoiceDocumentModel(
    InvoiceLabels Labels,
    string Title,
    string Number,
    DateOnly IssueDate,
    DateOnly SaleDate,
    DateOnly? DueDate,
    string? CorrectsNumber,
    string Currency,
    DateTime PostedAtUtc,
    DocumentParty Seller,
    DocumentParty Buyer,
    IReadOnlyList<InvoiceLineModel> Lines,
    IReadOnlyList<VatSummaryModel> VatSummary,
    decimal Net,
    decimal Vat,
    decimal Gross,
    decimal ExemptNet,
    string? ExemptionBasis,
    bool IsVatPayer,
    bool IsDraft = false,
    string? DisplayFormat = null);

/// <summary>
/// Renders the invoice with MigraDoc over PDFsharp, in the words of <see cref="InvoiceDocumentModel.Labels"/> and in the numbers and
/// dates of <see cref="PaperFormat"/>: a title with the logo, the two parties side by side, one row per line, and an end block of
/// the totals and two signature lines that never leaves the last two lines (decision 185). The PDF's creation date is the
/// invoice's posting date, so the same document renders the same header on any machine.
/// </summary>
internal static class InvoicePdfRenderer
{
    private const double LineSize = 9;
    private const double HeadSize = 8;
    private const double PaddingMm = 1;

    // Black and white only (GH #839 layout decision): no fill and no accent colour.
    private static readonly Color Rule = new(153, 153, 153);

    /// <summary>
    /// One render at a time per process (GH #903): PDFsharp 6.2 keeps fonts and glyph data in process-wide caches, and renders
    /// that ran together placed letters differently from a render done alone, past the margin included. A stored PDF is served for good.
    /// </summary>
    internal static Lock Gate { get; } = new();

    /// <summary>
    /// The lines table's columns in mm: No., name, quantity, unit, unit price, discount, net, VAT rate, VAT, amount. Each table is as
    /// wide as the text (180 mm).
    /// </summary>
    internal static IReadOnlyList<double> InvoiceWidths { get; } = [8, 46.6, 12, 12.2, 17, 13.5, 19, 13.7, 18, 20];

    /// <summary>The same for a price-change credit note: old price, new price and difference stand for the unit price.</summary>
    internal static IReadOnlyList<double> PriceChangeWidths { get; } = [7, 30.6, 11, 12.2, 15.6, 14.5, 14.5, 11.9, 17, 13.7, 15, 17];

    /// <summary>A non-payer's invoice: No., name, quantity, unit, unit price, discount, amount. No column names VAT, net or gross.</summary>
    internal static IReadOnlyList<double> NonPayerInvoiceWidths { get; } = [9, 75, 16, 17, 23, 15, 25];

    /// <summary>The same for a non-payer's price-change credit note, with old price, new price and difference.</summary>
    internal static IReadOnlyList<double> NonPayerPriceChangeWidths { get; } = [9, 59.6, 14, 14, 18, 18, 16, 13.4, 18];

    /// <summary>
    /// What a stored document records: the layout number and the language it was printed in, which matters because the company's
    /// country may change later. Bump the number whenever the layout changes. A stored document keeps
    /// its bytes and its number: nothing is rendered again.
    /// </summary>
    internal static string VersionFor(InvoiceLabels labels) => "5-" + labels.Language;

    /// <summary>The bytes of a complete PDF. <paramref name="logo"/> is the stored file, or null when the company has none.</summary>
    public static byte[] Render(InvoiceDocumentModel model, byte[]? logo)
    {
        ArgumentNullException.ThrowIfNull(model);
        lock (Gate)
        {
            return RenderAlone(model, logo);
        }
    }

    private static byte[] RenderAlone(InvoiceDocumentModel model, byte[]? logo)
    {
        EmbeddedFontResolver.Register();

        var document = Build(model, logo);
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();

        if (model.IsDraft)
        {
            Watermark(renderer.PdfDocument, model.Labels.DraftWatermark);
        }

        // The document is reproducible: its dates come from the posting, not from the clock of the machine that rendered it.
        renderer.PdfDocument.Info.CreationDate = model.PostedAtUtc;
        renderer.PdfDocument.Info.ModificationDate = model.PostedAtUtc;

        using var output = new MemoryStream();
        renderer.PdfDocument.Save(output, closeStream: false);
        return output.ToArray();
    }

    private static Document Build(InvoiceDocumentModel model, byte[]? logo)
    {
        var labels = model.Labels;
        var document = new Document();
        document.Info.Title = model.IsDraft ? $"{model.Title} {labels.DraftWatermark}" : $"{model.Title} {model.Number}";
        document.Info.Author = model.Seller.Name ?? "ErpCore";

        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = EmbeddedFontResolver.FamilyName;
        normal.Font.Size = 9;

        var section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(1.8);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.RightMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.FooterDistance = Unit.FromCentimeter(0.8);

        Footer(section, model);
        TitleBand(section, model, logo);
        Facts(section, model);
        Parties(section, model);
        new LinesTable(section, model).Add();

        return document;
    }

    private static void Footer(Section section, InvoiceDocumentModel model)
    {
        if (model.IsDraft)
        {
            var note = section.Footers.Primary.AddParagraph(model.Labels.DraftFooter);
            note.Format.Font.Size = 8;
            note.Format.Alignment = ParagraphAlignment.Center;
        }

        var pages = section.Footers.Primary.AddParagraph();
        pages.Format.Font.Size = 8;
        pages.Format.Alignment = ParagraphAlignment.Right;
        if (!model.IsDraft)
        {
            pages.AddText(model.Number + " · ");
        }

        pages.AddPageField();
        pages.AddText(" / ");
        pages.AddNumPagesField();
    }

    private static void TitleBand(Section section, InvoiceDocumentModel model, byte[]? logo)
    {
        var hasLogo = logo is { Length: > 0 };
        var table = AddTable(section);
        foreach (var width in hasLogo ? new[] { 4.0, 0.5, 13.5 } : [18.0])
        {
            table.AddColumn(Unit.FromCentimeter(width));
        }

        var row = table.AddRow();
        row.VerticalAlignment = VerticalAlignment.Center;
        if (hasLogo)
        {
            // MigraDoc takes images as file names, or as this base64 pseudo-protocol for bytes held in memory.
            var picture = row.Cells[0].AddParagraph();
            var image = picture.AddImage("base64:" + Convert.ToBase64String(logo!));
            FitLogo(image, logo!);
        }

        var cell = row.Cells[table.Columns.Count - 1];
        var title = cell.AddParagraph(model.Title);
        title.Format.Font.Size = 17;
        title.Format.Font.Bold = true;
        var number = cell.AddParagraph($"{model.Labels.Number} {(model.IsDraft ? model.Labels.DraftPending : model.Number)}");
        number.Format.Font.Size = 10;
    }

    /// <summary>A logo stays inside 3.4 × 1.6 cm, so a square or tall one does not push the document down the page.</summary>
    private static void FitLogo(Image image, byte[] logo)
    {
        const double width = 3.4;
        const double height = 1.6;
        using var stream = new MemoryStream(logo, writable: false);
        using var picture = XImage.FromStream(stream);
        image.LockAspectRatio = true;
        if (picture.PixelWidth * height >= picture.PixelHeight * width)
        {
            image.Width = Unit.FromCentimeter(width);
        }
        else
        {
            image.Height = Unit.FromCentimeter(height);
        }
    }

    private static void Facts(Section section, InvoiceDocumentModel model)
    {
        var labels = model.Labels;
        var format = Format(model);
        var facts = new List<(string Label, DateOnly Date)> { (labels.IssueDate, model.IssueDate) };

        // The sale date is printed only when it differs from the issue date, so the common case adds no line to read. A German
        // invoice states the time of supply always, also when it is the issue date.
        if (labels.AlwaysPrintSaleDate || model.SaleDate != model.IssueDate)
        {
            facts.Add((labels.SaleDate, model.SaleDate));
        }

        // A document posted before the field existed carries no term, and an empty label would be a lie; a new one always does.
        if (model.DueDate is { } due)
        {
            facts.Add((labels.DueDate, due));
        }

        var words = facts.Max(fact => PaperText.WidthMm(fact.Label, LineSize)) + 6;
        var table = AddTable(section);
        table.AddColumn(Unit.FromMillimeter(words));
        table.AddColumn(Unit.FromMillimeter(180 - words));
        Spacer(table, 3);
        foreach (var (label, date) in facts)
        {
            var row = table.AddRow();
            row.Cells[0].AddParagraph(label);
            row.Cells[1].AddParagraph(format.Date(date)).Format.Font.Bold = true;
        }

        if (model.CorrectsNumber is { Length: > 0 } corrected)
        {
            var row = table.AddRow();
            row.Cells[0].MergeRight = 1;
            row.Cells[0].AddParagraph(string.Format(CultureInfo.InvariantCulture, labels.CorrectsInvoice, corrected));
        }

        Spacer(table, 4);
    }

    private static void Parties(Section section, InvoiceDocumentModel model)
    {
        var table = AddTable(section);
        foreach (var width in new[] { 87.0, 6.0, 87.0 })
        {
            table.AddColumn(Unit.FromMillimeter(width));
        }

        var row = table.AddRow();
        row.TopPadding = Unit.FromMillimeter(1.5);
        var taxId = model.IsVatPayer ? model.Labels.TaxId : model.Labels.NonPayerTaxId;
        Party(row.Cells[0], model.Labels.Seller, taxId, model.Labels.Phone, model.Seller);
        Party(row.Cells[2], model.Labels.Buyer, taxId, model.Labels.Phone, model.Buyer);

        // The space above the lines belongs to this table: heading rows repeat on a new page only as a table's first rows.
        Spacer(table, 4);
    }

    private static void Party(Cell cell, string role, string taxIdLabel, string phoneLabel, DocumentParty party)
    {
        cell.Borders.Top.Width = 0.75;
        cell.AddParagraph(role).Format.Font.Size = 8;

        void Line(string text, double size = LineSize, bool bold = false)
        {
            var paragraph = cell.AddParagraph(PaperText.BreakLongWords(text, 87, size, bold));
            paragraph.Format.Font.Size = size;
            paragraph.Format.Font.Bold = bold;
        }

        if (party.Name is { Length: > 0 } name)
        {
            Line(name, 10, bold: true);
        }

        if (party.TaxId is { Length: > 0 } taxId)
        {
            Line($"{taxIdLabel}: {taxId}");
        }

        if (party.AddressLines.Count > 0)
        {
            Line(string.Join(", ", party.AddressLines));
        }

        if (party.Phone is { Length: > 0 } phone)
        {
            Line($"{phoneLabel} {phone}");
        }
    }

    /// <summary>One column of the lines table: its head, its cell, and whether its head names the currency.</summary>
    private sealed record Column(string Head, Func<InvoiceLineModel, string> Value, bool Money = false, bool Right = true);

    /// <summary>
    /// The lines and the end block, one table: only rows of one table can be kept together, and the last two lines, the totals and
    /// the signatures are one block that does not break.
    /// </summary>
    private sealed class LinesTable
    {
        private const int Name = 1;
        private const int Quantity = 2;
        private const int UnitWord = 3;

        private readonly InvoiceDocumentModel _model;
        private readonly InvoiceLabels _labels;
        private readonly PaperFormat _format;
        private readonly List<Column> _columns;
        private readonly IReadOnlyList<double> _widths;
        private readonly Table _table;
        private readonly double _headSize;
        private readonly double[] _sizes;

        public LinesTable(Section section, InvoiceDocumentModel model)
        {
            _model = model;
            _labels = model.Labels;
            _format = Format(model);

            // A price-change credit note prints the old price, the new price and their difference per unit; the amounts are
            // still the difference of the two states, computed at posting.
            var priceChange = model.Lines.Any(line => line.NewUnitPrice is not null);
            _columns = Columns(priceChange);
            _widths = (model.IsVatPayer, priceChange) switch
            {
                (true, false) => InvoiceWidths,
                (true, true) => PriceChangeWidths,
                (false, false) => NonPayerInvoiceWidths,
                (false, true) => NonPayerPriceChangeWidths,
            };

            _table = AddTable(section);
            _table.TopPadding = Unit.FromMillimeter(0.9);
            _table.BottomPadding = Unit.FromMillimeter(0.9);
            for (var index = 0; index < _columns.Count; index++)
            {
                var column = _table.AddColumn(Unit.FromMillimeter(_widths[index]));
                column.LeftPadding = Unit.FromMillimeter(index == 0 ? 0 : PaddingMm);
                column.RightPadding = Unit.FromMillimeter(index == _columns.Count - 1 ? 0 : PaddingMm);
            }

            // One size for all heads and one for each column, so a long word or a large sum shrinks its column and never leaves it.
            _headSize = _columns.Select((column, index) => PaperText.Fit(column.Head.Split(' '), RoomMm(index), HeadSize, bold: true)).Min();
            _sizes = [.. _columns.Select((column, index) => index == Name
                ? LineSize
                : PaperText.Fit(model.Lines.SelectMany(line => column.Value(line).Split(' ')).Concat(RateValues(index)), RoomMm(index), LineSize))];
        }

        private int Last => _columns.Count - 1;

        // From the right: amount, VAT, VAT rate, net, discount.
        private int Vat => Last - 1;

        private int VatRate => Last - 2;

        private int Net => Last - 3;

        public void Add()
        {
            Head();
            var rows = _model.Lines.Select(Line).ToList();
            var first = _table.Rows.Count;
            if (_model.IsVatPayer)
            {
                Rates();
                PayerTotal();
                Exemption();
            }
            else
            {
                NonPayerTotal();
            }

            Signatures();

            if (rows.Count > 0)
            {
                rows[^1].Borders.Bottom.Width = 1.25;
                rows[^1].Borders.Bottom.Color = Colors.Black;
            }

            // The block: each of its rows, the last two lines first, holds on to all the rows after it.
            for (var index = Math.Max(1, first - 2); index < _table.Rows.Count - 1; index++)
            {
                _table.Rows[index].KeepWith = _table.Rows.Count - 1 - index;
            }
        }

        private List<Column> Columns(bool priceChange)
        {
            var columns = new List<Column>
            {
                new(_labels.LineNo, line => line.LineNo.ToString(CultureInfo.InvariantCulture), Right: false),
                new(_labels.Name, line => line.ProductName, Right: false),
                new(_labels.Quantity, line => _format.Quantity(line.Quantity)),
                new(_labels.Unit, line => _labels.UnitName(line.UnitCode), Right: false),
            };
            if (priceChange)
            {
                columns.Add(new(_labels.OldPrice, line => _format.UnitAmount(line.UnitPrice), Money: true));
                columns.Add(new(_labels.NewPrice, line => _format.UnitAmount(line.NewUnitPrice ?? line.UnitPrice), Money: true));
                columns.Add(new(_labels.Difference, line => _format.UnitAmount(line.UnitPrice - (line.NewUnitPrice ?? line.UnitPrice)), Money: true));
            }
            else
            {
                columns.Add(new(_model.IsVatPayer ? _labels.UnitPrice : _labels.NonPayerUnitPrice, line => _format.UnitAmount(line.UnitPrice), Money: true));
            }

            columns.Add(new(_labels.Discount, line => _format.Quantity(line.DiscountPercent)));
            if (_model.IsVatPayer)
            {
                columns.Add(new(_labels.Net, line => _format.Amount(line.Net), Money: true));
                columns.Add(new(_labels.VatRate, line => Rate(line.Category, line.VatPercent)));
                columns.Add(new(_labels.VatAmount, line => _format.Amount(line.Vat), Money: true));
                columns.Add(new(_labels.Gross, line => _format.Amount(line.Gross), Money: true));
            }
            else
            {
                columns.Add(new(_labels.NonPayerAmount, line => _format.Amount(line.Gross), Money: true));
            }

            return columns;
        }

        private string Rate(VatCategory category, decimal percent) => category switch
        {
            VatCategory.Exempt => _labels.ExemptRate,
            VatCategory.NotSubject => _labels.NotSubjectRate,
            _ => _format.Percent(percent),
        };

        private double RoomMm(int column) =>
            _widths[column] - (column == 0 || column == Last ? PaddingMm : 2 * PaddingMm);

        /// <summary>What the rate rows print in that column: the sums there are larger than any line's.</summary>
        private IEnumerable<string> RateValues(int column)
        {
            if (!_model.IsVatPayer)
            {
                return [];
            }

            return column == Net ? _model.VatSummary.Select(rate => _format.Amount(rate.Net))
                : column == Vat ? _model.VatSummary.Select(rate => _format.Amount(rate.Vat))
                : column == Last ? _model.VatSummary.Select(rate => _format.Amount(rate.Net + rate.Vat))
                : [];
        }

        private void Head()
        {
            var row = _table.AddRow();
            row.HeadingFormat = true;
            row.Format.Font.Bold = true;
            row.Format.Font.Size = _headSize;
            row.VerticalAlignment = VerticalAlignment.Bottom;
            row.Borders.Bottom.Width = 1.25;
            for (var index = 0; index < _columns.Count; index++)
            {
                var column = _columns[index];
                var alignment = column.Right ? ParagraphAlignment.Right : ParagraphAlignment.Left;
                row.Cells[index].AddParagraph(column.Head).Format.Alignment = alignment;
                if (column.Money)
                {
                    row.Cells[index].AddParagraph($"({_model.Currency})").Format.Alignment = alignment;
                }
            }
        }

        private Row Line(InvoiceLineModel line)
        {
            var row = _table.AddRow();
            row.Borders.Bottom.Width = 0.5;
            row.Borders.Bottom.Color = Rule;
            for (var index = 0; index < _columns.Count; index++)
            {
                if (index == Name)
                {
                    row.Cells[index].AddParagraph(PaperText.BreakLongWords(line.ProductName, RoomMm(index), LineSize));
                    if (line.Characteristic is { } characteristic)
                    {
                        var series = string.Format(CultureInfo.InvariantCulture, _labels.Series, characteristic);
                        row.Cells[index].AddParagraph(PaperText.BreakLongWords(series, RoomMm(index), LineSize));
                    }
                }
                else
                {
                    Put(row, index, _columns[index].Value(line), _columns[index].Right);
                }
            }

            return row;
        }

        private void Put(Row row, int column, string text, bool right = true)
        {
            var paragraph = row.Cells[column].AddParagraph(text);
            paragraph.Format.Alignment = right ? ParagraphAlignment.Right : ParagraphAlignment.Left;
            paragraph.Format.Font.Size = _sizes[column];
        }

        /// <summary>The number of lines and the quantity of each unit; units are never added together.</summary>
        private string Counts() => string.Join(" · ", _model.Lines
            .GroupBy(line => _labels.UnitName(line.UnitCode), StringComparer.Ordinal)
            .Select(unit => $"{_format.Quantity(unit.Sum(line => line.Quantity))}\u00a0{unit.Key}")
            .Prepend(_labels.LineCount(_model.Lines.Count)));

        /// <summary>
        /// Each rate in the rate column, with its net, VAT and gross under the columns they add up. A rate that ends under the
        /// discount reads as a discount (GH #1697).
        /// </summary>
        private void Rates()
        {
            for (var index = 0; index < Math.Max(1, _model.VatSummary.Count); index++)
            {
                var row = EndRow(index == 0 ? 1.5 : 0.5);
                row.Cells[0].MergeRight = UnitWord;
                if (index == 0)
                {
                    row.Cells[0].AddParagraph(Counts());
                }

                if (index >= _model.VatSummary.Count)
                {
                    continue;
                }

                var rate = _model.VatSummary[index];
                Put(row, Net, _format.Amount(rate.Net));
                Put(row, VatRate, Rate(rate.Category, rate.VatPercent));
                Put(row, Vat, _format.Amount(rate.Vat));
                Put(row, Last, _format.Amount(rate.Net + rate.Vat));
            }
        }

        private void PayerTotal()
        {
            var total = WideRow(2).AddParagraph();
            total.Format.Alignment = ParagraphAlignment.Right;
            total.AddText($"{_labels.TotalNet}: {_format.Amount(_model.Net)}\u00a0 · \u00a0{_labels.TotalVat}: {_format.Amount(_model.Vat)}\u00a0 · \u00a0");
            Big(total);
        }

        private void NonPayerTotal()
        {
            var row = EndRow(1.5);
            row.Cells[0].MergeRight = Quantity;
            row.Cells[0].AddParagraph(Counts());
            row.Cells[UnitWord].MergeRight = Last - UnitWord;
            var total = row.Cells[UnitWord].AddParagraph();
            total.Format.Alignment = ParagraphAlignment.Right;
            Big(total);
        }

        private void Big(Paragraph paragraph)
        {
            var total = paragraph.AddFormattedText($"{_labels.TotalGross}: {_format.Money(_model.Gross, _model.Currency)}", TextFormat.Bold);
            total.Font.Size = 11;
        }

        /// <summary>Q14: the exempt-sales total and the stated basis, only when a VAT payer's document has exempt lines.</summary>
        private void Exemption()
        {
            if (_model.ExemptNet <= 0m)
            {
                return;
            }

            var cell = WideRow(2);
            cell.AddParagraph($"{_labels.ExemptSales}: {_format.Money(_model.ExemptNet, _model.Currency)}");
            if (_model.ExemptionBasis is { Length: > 0 } basis)
            {
                cell.AddParagraph(PaperText.BreakLongWords($"{_labels.ExemptionBasis}: {basis}", 180, LineSize));
            }
        }

        private void Signatures()
        {
            // A frame, because the two lines keep their own widths whatever columns the table has.
            var frame = WideRow(12).AddTextFrame();
            frame.Width = Unit.FromMillimeter(180);
            frame.Height = Unit.FromMillimeter(9);
            var table = frame.AddTable();
            table.Rows.LeftIndent = 0;
            table.LeftPadding = 0;
            table.RightPadding = 0;
            string[] words = [_labels.HandedOver, _labels.Received];
            foreach (var word in words)
            {
                var width = PaperText.WidthMm(word, LineSize) + 2;
                table.AddColumn(Unit.FromMillimeter(width));
                table.AddColumn(Unit.FromMillimeter(85 - width));
                if (table.Columns.Count == 2)
                {
                    table.AddColumn(Unit.FromMillimeter(10));
                }
            }

            var signatures = table.AddRow();
            var hints = table.AddRow();
            hints.TopPadding = Unit.FromMillimeter(0.5);
            for (var index = 0; index < words.Length; index++)
            {
                signatures.Cells[index * 3].AddParagraph(words[index]);
                signatures.Cells[(index * 3) + 1].Borders.Bottom.Width = 0.75;
                var hint = hints.Cells[(index * 3) + 1].AddParagraph(_labels.SignHint);
                hint.Format.Alignment = ParagraphAlignment.Right;
                hint.Format.Font.Size = 7;
            }
        }

        private Cell WideRow(double topMm)
        {
            var row = EndRow(topMm);
            row.Cells[0].MergeRight = Last;
            return row.Cells[0];
        }

        private Row EndRow(double topMm)
        {
            var row = _table.AddRow();
            row.TopPadding = Unit.FromMillimeter(topMm);
            row.BottomPadding = 0;
            return row;
        }
    }

    private static PaperFormat Format(InvoiceDocumentModel model) => PaperFormat.For(model.DisplayFormat, model.Labels.Language);

    /// <summary>A table whose text starts and ends at the page's margins.</summary>
    private static Table AddTable(Section section)
    {
        var table = section.AddTable();
        table.Rows.LeftIndent = 0;
        table.LeftPadding = 0;
        table.RightPadding = 0;
        return table;
    }

    /// <summary>An empty row of a fixed height: space between blocks that are tables.</summary>
    private static void Spacer(Table table, double millimetres)
    {
        var row = table.AddRow();
        row.Height = Unit.FromMillimeter(millimetres);
        row.HeightRule = RowHeightRule.Exactly;
    }

    /// <summary>A light diagonal word across the middle of every page, sized so that the longest one stays on the page.</summary>
    private static void Watermark(PdfSharp.Pdf.PdfDocument pdf, string word)
    {
        const double size = 96;
        var brush = new XSolidBrush(XColor.FromArgb(48, 128, 128, 128));
        foreach (var page in pdf.Pages)
        {
            using var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            var width = page.Width.Point;
            var height = page.Height.Point;
            var measured = graphics.MeasureString(word, new XFont(EmbeddedFontResolver.FamilyName, size, XFontStyleEx.Bold)).Width;
            var fitted = Math.Min(size, size * Math.Sqrt((width * width) + (height * height)) * 0.75 / measured);
            graphics.TranslateTransform(width / 2, height / 2);
            graphics.RotateTransform(-Math.Atan2(height, width) * 180 / Math.PI);
            graphics.DrawString(word, new XFont(EmbeddedFontResolver.FamilyName, fitted, XFontStyleEx.Bold), brush, new XPoint(0, 0), XStringFormats.Center);
        }
    }
}
