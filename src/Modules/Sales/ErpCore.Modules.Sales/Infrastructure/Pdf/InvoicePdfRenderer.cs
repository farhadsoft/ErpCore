using System.Globalization;
using MigraDoc.DocumentObjectModel;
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
    decimal Vat,
    decimal Gross,
    decimal? NewUnitPrice = null);

/// <summary>One VAT rate's share of the document: the code stays beside the percent, so PL <c>zw</c> and <c>0</c> never merge.</summary>
internal sealed record VatSummaryModel(string RateCode, decimal VatPercent, decimal Net, decimal Vat);

/// <summary>
/// Everything the PDF prints, taken from the invoice snapshot: the document reproduces itself even after the customer or the
/// company profile changes. The renderer parses no JSON and reads no database.
/// </summary>
internal sealed record InvoiceDocumentModel(
    string Title,
    string Subtitle,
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
    bool IsDraft = false);

/// <summary>
/// Renders the invoice with MigraDoc over PDFsharp. Labels are English plus the Polish document title; localization is out of v0.1.
/// A logo is drawn top-left when the company has one. The PDF's creation date is the invoice's posting date, so the same document
/// renders the same header on any machine.
/// </summary>
internal static class InvoicePdfRenderer
{
    /// <summary>Bumped whenever the layout changes in a way that must invalidate a stored document.</summary>
    internal const string Version = "1";

    /// <summary>The diagonal word on every page of a draft preview; typed in capitals, never produced by a casing rule (AZ dotted I).</summary>
    internal const string DraftWatermark = "QARALAMA";

    /// <summary>Where a draft prints its number: a draft has none until posting assigns one.</summary>
    internal const string DraftNumberLine = "№: yazılışdan sonra";

    /// <summary>The footer of every draft page: the preview is a picture of the layout, not a document anyone may book.</summary>
    internal const string DraftFooter = "Önbaxış: mühasibat sənədi deyil. / Preview: not an accounting document.";

    /// <summary>The bytes of a complete PDF. <paramref name="logo"/> is the stored file, or null when the company has none.</summary>
    public static byte[] Render(InvoiceDocumentModel model, byte[]? logo)
    {
        ArgumentNullException.ThrowIfNull(model);
        EmbeddedFontResolver.Register();

        var document = Build(model, logo);
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();

        if (model.IsDraft)
        {
            Watermark(renderer.PdfDocument);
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
        var document = new Document();
        document.Info.Title = model.IsDraft ? $"{model.Title} {DraftWatermark}" : $"{model.Title} {model.Number}";
        document.Info.Author = model.Seller.Name ?? "ErpCore";

        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = EmbeddedFontResolver.FamilyName;
        normal.Font.Size = 9;

        var section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.RightMargin = Unit.FromCentimeter(1.5);

        if (model.IsDraft)
        {
            var footer = section.Footers.Primary.AddParagraph(DraftFooter);
            footer.Format.Font.Size = 8;
            footer.Format.Alignment = ParagraphAlignment.Center;
        }

        if (logo is { Length: > 0 })
        {
            // MigraDoc takes images as file names, or as this base64 pseudo-protocol for bytes held in memory.
            var image = section.AddParagraph().AddImage("base64:" + Convert.ToBase64String(logo));
            image.LockAspectRatio = true;
            image.Width = Unit.FromCentimeter(4);
        }

        var title = section.AddParagraph(model.Title);
        title.Format.Font.Size = 16;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromCentimeter(0.3);

        var subtitle = section.AddParagraph(model.Subtitle);
        subtitle.Format.Font.Size = 10;
        subtitle.Format.SpaceAfter = Unit.FromCentimeter(0.4);

        Line(section, model.IsDraft ? DraftNumberLine : $"Number: {model.Number}");
        Line(section, $"Issue date: {Date(model.IssueDate)}");

        // The sale date is printed only when it differs from the issue date: the common case adds no line to read.
        if (model.SaleDate != model.IssueDate)
        {
            Line(section, $"Data sprzedaży / Sale date: {Date(model.SaleDate)}");
        }

        // A document posted before the field existed carries no term, and an empty label would be a lie; a new one always does.
        if (model.DueDate is { } due)
        {
            Line(section, $"Termin płatności / Due date: {Date(due)}");
        }

        if (model.CorrectsNumber is { Length: > 0 } corrected)
        {
            Line(section, $"Corrects invoice {corrected}");
        }

        section.AddParagraph().Format.SpaceAfter = Unit.FromCentimeter(0.2);
        Party(section, "Seller", model.Seller);
        Party(section, "Buyer", model.Buyer);

        LinesTable(section, model);
        SummaryTables(section, model);
        Exemption(section, model);

        return document;
    }

    /// <summary>A light diagonal QARALAMA across the middle of every page, drawn over the rendered layout.</summary>
    private static void Watermark(PdfSharp.Pdf.PdfDocument pdf)
    {
        var font = new XFont(EmbeddedFontResolver.FamilyName, 96, XFontStyleEx.Bold);
        var brush = new XSolidBrush(XColor.FromArgb(48, 128, 128, 128));
        foreach (var page in pdf.Pages)
        {
            using var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            var width = page.Width.Point;
            var height = page.Height.Point;
            graphics.TranslateTransform(width / 2, height / 2);
            graphics.RotateTransform(-Math.Atan2(height, width) * 180 / Math.PI);
            graphics.DrawString(DraftWatermark, font, brush, new XPoint(0, 0), XStringFormats.Center);
        }
    }

    private static void Line(Section section, string text) => section.AddParagraph(text);

    private static void Party(Section section, string label, DocumentParty party)
    {
        var heading = section.AddParagraph(label);
        heading.Format.Font.Bold = true;
        heading.Format.SpaceBefore = Unit.FromCentimeter(0.3);

        if (party.Name is { Length: > 0 } name)
        {
            section.AddParagraph(name);
        }

        if (party.TaxId is { Length: > 0 } taxId)
        {
            section.AddParagraph($"Tax ID: {taxId}");
        }

        foreach (var addressLine in party.AddressLines)
        {
            section.AddParagraph(addressLine);
        }
    }

    private static void LinesTable(Section section, InvoiceDocumentModel model)
    {
        var table = section.AddTable();
        table.Borders.Width = 0.25;
        table.Borders.Color = Colors.Gray;
        table.Format.Font.Size = 8;
        table.Format.SpaceBefore = Unit.FromCentimeter(0.5);

        // A price-change credit note prints the old price, the new price and their difference per unit; the amounts are
        // still the difference of the two states, computed at posting.
        if (model.Lines.Any(line => line.NewUnitPrice is not null))
        {
            foreach (var width in new[] { 0.8, 3.6, 1.2, 1.0, 1.6, 1.6, 1.6, 1.0, 1.6, 1.0, 1.4, 1.6 })
            {
                table.AddColumn(Unit.FromCentimeter(width));
            }

            HeaderRow(table, "No.", "Name", "Qty", "Unit", "Old price", "New price", "Difference", "Disc. %", "Net", "VAT %", "VAT", "Gross");
            foreach (var line in model.Lines)
            {
                var newPrice = line.NewUnitPrice ?? line.UnitPrice;
                var row = table.AddRow();
                row.Cells[0].AddParagraph(line.LineNo.ToString(CultureInfo.InvariantCulture));
                row.Cells[1].AddParagraph(line.ProductName);
                Right(row.Cells[2], line.Quantity.ToString("0.####", CultureInfo.InvariantCulture));
                row.Cells[3].AddParagraph(line.UnitCode);
                Right(row.Cells[4], UnitAmount(line.UnitPrice, model.Currency));
                Right(row.Cells[5], UnitAmount(newPrice, model.Currency));
                Right(row.Cells[6], UnitAmount(line.UnitPrice - newPrice, model.Currency));
                Right(row.Cells[7], line.DiscountPercent.ToString("0.##", CultureInfo.InvariantCulture));
                Right(row.Cells[8], Amount(line.Net, model.Currency));
                Right(row.Cells[9], Percent(line.VatPercent));
                Right(row.Cells[10], Amount(line.Vat, model.Currency));
                Right(row.Cells[11], Amount(line.Gross, model.Currency));
            }

            return;
        }

        foreach (var width in new[] { 1.0, 5.2, 1.5, 1.2, 1.8, 1.2, 1.8, 1.2, 1.8, 2.0 })
        {
            table.AddColumn(Unit.FromCentimeter(width));
        }

        HeaderRow(table, "No.", "Name", "Qty", "Unit", "Unit price", "Disc. %", "Net", "VAT %", "VAT", "Gross");

        foreach (var line in model.Lines)
        {
            var row = table.AddRow();
            row.Cells[0].AddParagraph(line.LineNo.ToString(CultureInfo.InvariantCulture));
            row.Cells[1].AddParagraph(line.ProductName);
            Right(row.Cells[2], line.Quantity.ToString("0.####", CultureInfo.InvariantCulture));
            row.Cells[3].AddParagraph(line.UnitCode);
            Right(row.Cells[4], Amount(line.UnitPrice, model.Currency));
            Right(row.Cells[5], line.DiscountPercent.ToString("0.##", CultureInfo.InvariantCulture));
            Right(row.Cells[6], Amount(line.Net, model.Currency));
            Right(row.Cells[7], Percent(line.VatPercent));
            Right(row.Cells[8], Amount(line.Vat, model.Currency));
            Right(row.Cells[9], Amount(line.Gross, model.Currency));
        }
    }

    private static void SummaryTables(Section section, InvoiceDocumentModel model)
    {
        var table = section.AddTable();
        table.Borders.Width = 0.25;
        table.Borders.Color = Colors.Gray;
        table.Format.Font.Size = 8;
        table.Format.SpaceBefore = Unit.FromCentimeter(0.4);
        table.AddColumn(Unit.FromCentimeter(1.5));
        table.AddColumn(Unit.FromCentimeter(2.0));
        table.AddColumn(Unit.FromCentimeter(3.0));
        table.AddColumn(Unit.FromCentimeter(3.0));

        HeaderRow(table, "Rate", "VAT %", "Net", "VAT");
        foreach (var rate in model.VatSummary)
        {
            var row = table.AddRow();
            row.Cells[0].AddParagraph(rate.RateCode);
            Right(row.Cells[1], Percent(rate.VatPercent));
            Right(row.Cells[2], Amount(rate.Net, model.Currency));
            Right(row.Cells[3], Amount(rate.Vat, model.Currency));
        }

        var totals = section.AddTable();
        totals.Format.Font.Size = 9;
        totals.Format.Font.Bold = true;
        totals.Format.SpaceBefore = Unit.FromCentimeter(0.3);
        totals.AddColumn(Unit.FromCentimeter(4.0));
        totals.AddColumn(Unit.FromCentimeter(3.0));

        Total(totals, "Net total", Amount(model.Net, model.Currency));
        Total(totals, "VAT", Amount(model.Vat, model.Currency));
        Total(totals, "Total", Amount(model.Gross, model.Currency));
    }

    /// <summary>Q14: the exempt-sales total and the stated basis, only when the document has exempt lines.</summary>
    private static void Exemption(Section section, InvoiceDocumentModel model)
    {
        if (model.ExemptNet <= 0m)
        {
            return;
        }

        var total = section.AddParagraph($"Exempt sales: {Amount(model.ExemptNet, model.Currency)}");
        total.Format.SpaceBefore = Unit.FromCentimeter(0.3);
        if (model.ExemptionBasis is { Length: > 0 } basis)
        {
            section.AddParagraph($"Exemption basis: {basis}");
        }
    }

    private static void HeaderRow(Table table, params string[] headers)
    {
        var row = table.AddRow();
        row.HeadingFormat = true;
        row.Format.Font.Bold = true;
        for (var index = 0; index < headers.Length; index++)
        {
            row.Cells[index].AddParagraph(headers[index]);
        }
    }

    private static void Total(Table table, string label, string value)
    {
        var row = table.AddRow();
        row.Cells[0].AddParagraph(label);
        Right(row.Cells[1], value);
    }

    private static void Right(Cell cell, string text)
    {
        var paragraph = cell.AddParagraph(text);
        paragraph.Format.Alignment = ParagraphAlignment.Right;
    }

    /// <summary>Money is invariant <c>0.00</c> plus its ISO code: a Polish reader sees the same digits as the stored decimal.</summary>
    private static string Amount(decimal value, string currency) =>
        value.ToString("0.00", CultureInfo.InvariantCulture) + " " + currency;

    /// <summary>A price change's unit prices keep up to 4 decimals, so a change below a cent does not print as no change.</summary>
    private static string UnitAmount(decimal value, string currency) =>
        value.ToString("0.00##", CultureInfo.InvariantCulture) + " " + currency;

    private static string Percent(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture) + " %";

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
