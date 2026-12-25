using System.Globalization;
using ErpCore.Modules.Catalog.Contracts;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Shapes;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Drawing;

namespace ErpCore.Modules.Sales.Infrastructure.Pdf;

/// <summary>The seller or buyer block a document prints: what was snapshotted at posting, never the live row.</summary>
internal sealed record DocumentParty(string? Name, string? TaxId, IReadOnlyList<string> AddressLines);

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
    bool IsDraft = false);

/// <summary>
/// Renders the invoice with MigraDoc over PDFsharp, in the words of <see cref="InvoiceDocumentModel.Labels"/>: a title row with
/// the logo, the two parties side by side, and each line's name above its figures, so long words and long names both have room.
/// The currency stands in the column heads and on the totals. The PDF's creation date is the invoice's posting date, so the same
/// document renders the same header on any machine.
/// </summary>
internal static class InvoicePdfRenderer
{
    // Black and white only (GH #839 layout decision): a neutral grey fill, no accent colour.
    private static readonly Color Tint = new(238, 238, 238);
    private static readonly Color Rule = new(140, 140, 140);

    /// <summary>
    /// One render at a time per process (GH #903): PDFsharp 6.2 keeps fonts and glyph data in process-wide caches, and renders
    /// that ran together placed letters differently from a render done alone, past the margin included. A stored PDF is served for good.
    /// </summary>
    internal static Lock Gate { get; } = new();

    /// <summary>
    /// The lines table's columns in cm, No. first: quantity, unit, unit price, discount, net, VAT rate, VAT, gross. The name has
    /// its own row. Each table is as wide as the text (18 cm) and each column holds its longest head word in every language.
    /// </summary>
    internal static IReadOnlyList<double> InvoiceWidths { get; } = [0.9, 1.8, 1.5, 2.5, 1.7, 2.6, 1.9, 2.4, 2.7];

    /// <summary>The same for a price-change credit note: old price, new price and difference stand for the unit price.</summary>
    internal static IReadOnlyList<double> PriceChangeWidths { get; } = [0.9, 1.55, 1.25, 1.8, 1.8, 1.7, 1.4, 1.9, 1.7, 2.0, 2.0];

    /// <summary>A non-payer's invoice: No., quantity, unit, unit price, discount, amount. No column names VAT, net or gross.</summary>
    internal static IReadOnlyList<double> NonPayerInvoiceWidths { get; } = [0.9, 2.4, 2.4, 4.2, 3.0, 5.1];

    /// <summary>The same for a non-payer's price-change credit note, with old price, new price and difference.</summary>
    internal static IReadOnlyList<double> NonPayerPriceChangeWidths { get; } = [0.9, 2.0, 1.8, 2.6, 2.6, 2.6, 2.2, 3.3];

    /// <summary>
    /// What a stored document records: the layout number and the language it was printed in, which matters because the company's
    /// country may change later. Bump the number whenever the layout changes in a way that must invalidate a stored document.
    /// </summary>
    internal static string VersionFor(InvoiceLabels labels) => "3-" + labels.Language;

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
        section.PageSetup.BottomMargin = Unit.FromCentimeter(2.2);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.RightMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.FooterDistance = Unit.FromCentimeter(0.8);

        Footer(section, model);
        TitleBand(section, model, logo);
        Facts(section, model);
        Parties(section, model);
        LinesTable(section, model);
        SummaryTables(section, model);
        Exemption(section, model);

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
        var table = section.AddTable();
        table.Rows.LeftIndent = 0;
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
        var number = cell.AddParagraph($"{model.Labels.Number}: {(model.IsDraft ? model.Labels.DraftPending : model.Number)}");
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
        var table = section.AddTable();
        table.Format.SpaceAfter = 0;
        table.Rows.LeftIndent = 0;
        table.AddColumn(Unit.FromCentimeter(7.0));
        table.AddColumn(Unit.FromCentimeter(11.0));
        Spacer(table, 0.3);

        Fact(table, labels.IssueDate, Date(model.IssueDate));

        // The sale date is printed only when it differs from the issue date, so the common case adds no line to read. A German
        // invoice states the time of supply always, also when it is the issue date.
        if (labels.AlwaysPrintSaleDate || model.SaleDate != model.IssueDate)
        {
            Fact(table, labels.SaleDate, Date(model.SaleDate));
        }

        // A document posted before the field existed carries no term, and an empty label would be a lie; a new one always does.
        if (model.DueDate is { } due)
        {
            Fact(table, labels.DueDate, Date(due));
        }

        if (model.CorrectsNumber is { Length: > 0 } corrected)
        {
            var row = table.AddRow();
            row.Cells[0].MergeRight = 1;
            row.Cells[0].AddParagraph(string.Format(CultureInfo.InvariantCulture, labels.CorrectsInvoice, corrected));
        }

        Spacer(table, 0.3);
    }

    private static void Fact(Table table, string label, string value)
    {
        var row = table.AddRow();
        row.Cells[0].AddParagraph(label);
        row.Cells[1].AddParagraph(value).Format.Font.Bold = true;
    }

    private static void Parties(Section section, InvoiceDocumentModel model)
    {
        var table = section.AddTable();
        table.Rows.LeftIndent = 0;
        table.AddColumn(Unit.FromCentimeter(8.8));
        table.AddColumn(Unit.FromCentimeter(0.4));
        table.AddColumn(Unit.FromCentimeter(8.8));
        var row = table.AddRow();
        var taxId = model.IsVatPayer ? model.Labels.TaxId : model.Labels.NonPayerTaxId;
        Party(row.Cells[0], model.Labels.Seller, taxId, model.Seller);
        Party(row.Cells[2], model.Labels.Buyer, taxId, model.Buyer);

        // The space above the lines belongs to this table: heading rows repeat on a new page only as a table's first rows.
        Spacer(table, 0.4);
    }

    private static void Party(Cell cell, string label, string taxIdLabel, DocumentParty party)
    {
        cell.Shading.Color = Tint;
        var heading = cell.AddParagraph(label);
        heading.Format.Font.Bold = true;
        heading.Format.SpaceBefore = Unit.FromCentimeter(0.15);

        if (party.Name is { Length: > 0 } name)
        {
            cell.AddParagraph(name).Format.Font.Bold = true;
        }

        if (party.TaxId is { Length: > 0 } taxId)
        {
            cell.AddParagraph($"{taxIdLabel}: {taxId}");
        }

        foreach (var addressLine in party.AddressLines)
        {
            cell.AddParagraph(addressLine);
        }
    }

    /// <summary>One column of the lines table below the name: its head, its cell, and whether it prints money.</summary>
    private sealed record Column(
        string Head,
        Func<InvoiceLineModel, string> Value,
        bool Money = false,
        bool Right = true);

    private static void LinesTable(Section section, InvoiceDocumentModel model)
    {
        var labels = model.Labels;

        // A price-change credit note prints the old price, the new price and their difference per unit; the amounts are
        // still the difference of the two states, computed at posting.
        var priceChange = model.Lines.Any(line => line.NewUnitPrice is not null);
        var columns = new List<Column>
        {
            new(labels.Quantity, line => line.Quantity.ToString("0.####", CultureInfo.InvariantCulture)),
            new(labels.Unit, line => labels.UnitName(line.UnitCode), Right: false),
        };
        if (priceChange)
        {
            columns.Add(new(labels.OldPrice, line => UnitAmount(line.UnitPrice), Money: true));
            columns.Add(new(labels.NewPrice, line => UnitAmount(line.NewUnitPrice ?? line.UnitPrice), Money: true));
            columns.Add(new(labels.Difference, line => UnitAmount(line.UnitPrice - (line.NewUnitPrice ?? line.UnitPrice)), Money: true));
        }
        else
        {
            columns.Add(new(model.IsVatPayer ? labels.UnitPrice : labels.NonPayerUnitPrice, line => Amount(line.UnitPrice), Money: true));
        }

        columns.Add(new(labels.Discount, line => line.DiscountPercent.ToString("0.##", CultureInfo.InvariantCulture)));
        if (model.IsVatPayer)
        {
            columns.Add(new(labels.Net, line => Amount(line.Net), Money: true));
            columns.Add(new(labels.VatRate, line => line.Category switch
            {
                VatCategory.Exempt => labels.ExemptRate,
                VatCategory.NotSubject => labels.NotSubjectRate,
                _ => Percent(line.VatPercent),
            }));
            columns.Add(new(labels.VatAmount, line => Amount(line.Vat), Money: true));
            columns.Add(new(labels.Gross, line => Amount(line.Gross), Money: true));
        }
        else
        {
            columns.Add(new(labels.NonPayerAmount, line => Amount(line.Gross), Money: true));
        }

        var widths = (model.IsVatPayer, priceChange) switch
        {
            (true, false) => InvoiceWidths,
            (true, true) => PriceChangeWidths,
            (false, false) => NonPayerInvoiceWidths,
            (false, true) => NonPayerPriceChangeWidths,
        };

        var table = section.AddTable();
        table.Rows.LeftIndent = 0;
        table.Format.Font.Size = 8;
        table.Format.SpaceBefore = 0;
        foreach (var width in widths)
        {
            table.AddColumn(Unit.FromCentimeter(width));
        }

        LinesHead(table, model, columns);

        foreach (var line in model.Lines)
        {
            // The name has the whole width; its figures stand under it, and a page break never separates the two.
            var names = table.AddRow();
            names.KeepWith = 1;
            names.TopPadding = Unit.FromPoint(3);
            names.Cells[0].AddParagraph(line.LineNo.ToString(CultureInfo.InvariantCulture));
            names.Cells[1].MergeRight = columns.Count - 1;
            names.Cells[1].AddParagraph(line.ProductName);
            if (line.Characteristic is { } characteristic)
            {
                names.Cells[1].AddParagraph(string.Format(CultureInfo.InvariantCulture, model.Labels.Series, characteristic));
            }


            var figures = table.AddRow();
            figures.BottomPadding = Unit.FromPoint(3);
            figures.Borders.Bottom.Width = 0.5;
            figures.Borders.Bottom.Color = Rule;
            for (var index = 0; index < columns.Count; index++)
            {
                var paragraph = figures.Cells[index + 1].AddParagraph(columns[index].Value(line));
                paragraph.Format.Alignment = columns[index].Right ? ParagraphAlignment.Right : ParagraphAlignment.Left;
            }

            names.Cells[0].MergeDown = 1;
            names.Cells[0].Borders.Bottom.Width = 0.5;
            names.Cells[0].Borders.Bottom.Color = Rule;
        }
    }

    private static void LinesHead(Table table, InvoiceDocumentModel model, List<Column> columns)
    {
        var names = table.AddRow();
        names.HeadingFormat = true;
        names.KeepWith = 1;
        names.Shading.Color = Tint;
        names.Format.Font.Bold = true;
        names.Format.Font.Size = 7;

        var heads = table.AddRow();
        heads.HeadingFormat = true;
        heads.Shading.Color = Tint;
        heads.Format.Font.Bold = true;
        heads.Format.Font.Size = 7;
        heads.VerticalAlignment = VerticalAlignment.Bottom;
        heads.BottomPadding = Unit.FromPoint(2);
        heads.Borders.Bottom.Width = 1.25;

        names.Cells[0].MergeDown = 1;
        names.Cells[0].VerticalAlignment = VerticalAlignment.Bottom;
        names.Cells[0].Borders.Bottom.Width = 1.25;
        names.Cells[0].AddParagraph(model.Labels.LineNo);
        names.Cells[1].MergeRight = columns.Count - 1;
        names.Cells[1].AddParagraph(model.Labels.Name);

        for (var index = 0; index < columns.Count; index++)
        {
            var column = columns[index];
            var alignment = column.Right ? ParagraphAlignment.Right : ParagraphAlignment.Left;
            heads.Cells[index + 1].AddParagraph(column.Head).Format.Alignment = alignment;
            if (column.Money)
            {
                var currency = heads.Cells[index + 1].AddParagraph($"({model.Currency})");
                currency.Format.Alignment = alignment;
                currency.Format.Font.Bold = false;
            }
        }
    }

    private static void SummaryTables(Section section, InvoiceDocumentModel model)
    {
        if (model.IsVatPayer)
        {
            RateTable(section, model);
        }

        var labels = model.Labels;
        var totals = section.AddTable();
        totals.Rows.LeftIndent = Unit.FromCentimeter(4.2);
        totals.AddColumn(Unit.FromCentimeter(7.8));
        totals.AddColumn(Unit.FromCentimeter(6.0));

        if (model.IsVatPayer)
        {
            Total(totals, labels.TotalNet, $"{Amount(model.Net)} {model.Currency}").KeepWith = 2;
            Total(totals, labels.TotalVat, $"{Amount(model.Vat)} {model.Currency}");
        }
        else
        {
            Spacer(totals, 0.4);
        }

        var gross = Total(totals, labels.TotalGross, $"{Amount(model.Gross)} {model.Currency}");
        gross.Format.Font.Size = 11;
        gross.Format.Font.Bold = true;
        gross.Shading.Color = Tint;
        gross.Borders.Top.Width = 1.25;
        gross.Borders.Bottom.Width = 1.25;
    }

    /// <summary>Net and VAT per rate; a non-payer's document has none.</summary>
    private static void RateTable(Section section, InvoiceDocumentModel model)
    {
        var labels = model.Labels;
        var table = section.AddTable();
        table.Format.Font.Size = 8;
        table.Rows.LeftIndent = Unit.FromCentimeter(4.2);
        foreach (var width in new[] { 5.8, 4.0, 4.0 })
        {
            table.AddColumn(Unit.FromCentimeter(width));
        }

        Spacer(table, 0.4);
        var head = table.AddRow();
        head.HeadingFormat = true;
        head.Shading.Color = Tint;
        head.Format.Font.Bold = true;
        head.Borders.Bottom.Width = 1.25;
        head.Cells[0].AddParagraph(labels.VatRate);
        Right(head.Cells[1], labels.Net);
        Right(head.Cells[2], labels.VatAmount);

        foreach (var rate in model.VatSummary)
        {
            var row = table.AddRow();
            row.Borders.Bottom.Width = 0.5;
            row.Borders.Bottom.Color = Rule;
            row.Cells[0].AddParagraph(rate.Category switch
            {
                VatCategory.Exempt => labels.ExemptRateTotal,
                VatCategory.NotSubject => labels.NotSubjectRateTotal,
                _ => Percent(rate.VatPercent),
            });
            Right(row.Cells[1], Amount(rate.Net));
            Right(row.Cells[2], Amount(rate.Vat));
        }
    }

    /// <summary>Q14: the exempt-sales total and the stated basis, only when a VAT payer's document has exempt lines.</summary>
    private static void Exemption(Section section, InvoiceDocumentModel model)
    {
        if (!model.IsVatPayer || model.ExemptNet <= 0m)
        {
            return;
        }

        var total = section.AddParagraph($"{model.Labels.ExemptSales}: {Amount(model.ExemptNet)} {model.Currency}");
        total.Format.SpaceBefore = Unit.FromCentimeter(0.3);
        if (model.ExemptionBasis is { Length: > 0 } basis)
        {
            section.AddParagraph($"{model.Labels.ExemptionBasis}: {basis}");
        }
    }

    private static Row Total(Table table, string label, string value)
    {
        var row = table.AddRow();
        row.TopPadding = Unit.FromPoint(2);
        row.BottomPadding = Unit.FromPoint(2);
        row.Cells[0].AddParagraph(label);
        var paragraph = row.Cells[1].AddParagraph(value);
        paragraph.Format.Alignment = ParagraphAlignment.Right;
        paragraph.Format.Font.Bold = true;
        return row;
    }

    private static void Right(Cell cell, string text)
    {
        var paragraph = cell.AddParagraph(text);
        paragraph.Format.Alignment = ParagraphAlignment.Right;
    }

    /// <summary>An empty row of a fixed height: space between blocks that are tables.</summary>
    private static void Spacer(Table table, double centimetres)
    {
        var row = table.AddRow();
        row.Height = Unit.FromCentimeter(centimetres);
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

    /// <summary>Money is invariant <c>0.00</c> plus its ISO code: a Polish reader sees the same digits as the stored decimal.</summary>
    private static string Amount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>A price change's unit prices keep up to 4 decimals, so a change below a cent does not print as no change.</summary>
    private static string UnitAmount(decimal value) => value.ToString("0.00##", CultureInfo.InvariantCulture);

    private static string Percent(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture) + " %";

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
