using System.Text;
using ErpCore.Modules.Sales.Infrastructure.Pdf;
using UglyToad.PdfPig;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>
/// The rendered invoice: it must be a PDF, carry the number and the money the posting computed, and print Polish and Ukrainian
/// letters — which proves the embedded font actually covers them, not just that the characters were typed. The PDFsharp build used
/// here has no text extraction, so the page is read back with PdfPig (Apache-2.0, test only).
/// </summary>
public sealed class InvoicePdfRendererTests
{
    [Fact]
    public void A_rendered_invoice_carries_its_number_money_and_extended_latin_letters()
    {
        var pdf = InvoicePdfRenderer.Render(Model(saleDate: new DateOnly(2026, 11, 28)), logo: null);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        var text = Text(pdf);
        Assert.Contains("FV/2026/0001", text);
        Assert.Contains("73.80", text);
        // The receivable is aged by this date, so the payer reads it on the document too.
        Assert.Contains("Due date", text);
        Assert.Contains("2026-12-12", text);
        Assert.Contains("ł", text);
        Assert.Contains("ї", text);
    }

    [Fact]
    public void A_draft_preview_carries_the_watermark_and_no_number()
    {
        // The model even carries a number: a draft must print none of it, in the page or in the PDF's own title.
        var pdf = InvoicePdfRenderer.Render(Model(saleDate: new DateOnly(2026, 11, 28)) with { IsDraft = true }, logo: null);

        var text = Text(pdf);
        Assert.Contains("QARALAMA", Letters(pdf));
        Assert.Contains("yazılışdan sonra", text);
        Assert.Contains("mühasibat sənədi deyil", text);
        Assert.DoesNotContain("FV/2026/0001", text);
        Assert.DoesNotContain("Number:", text);
        using var document = PdfDocument.Open(pdf);
        Assert.DoesNotContain("FV/2026/0001", document.Information.Title ?? string.Empty);
        Assert.Contains("73.80", text);
    }

    [Fact]
    public void A_posted_document_carries_no_draft_marks()
    {
        var pdf = InvoicePdfRenderer.Render(Model(saleDate: new DateOnly(2026, 11, 28)), logo: null);
        var text = Text(pdf);

        Assert.DoesNotContain("QARALAMA", Letters(pdf));
        Assert.DoesNotContain("yazılışdan", text);
        Assert.DoesNotContain("mühasibat", text);
        Assert.Contains("Number: FV/2026/0001", text);
    }

    [Fact]
    public void A_company_logo_is_drawn_into_the_document()
    {
        // The 1×1 PNG the Identity tests upload: MigraDoc takes the bytes through its base64 pseudo-protocol, and PdfPig must find
        // the embedded image in the page afterwards.
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

        var pdf = InvoicePdfRenderer.Render(Model(saleDate: new DateOnly(2026, 11, 28)), png);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        using var document = PdfDocument.Open(pdf);
        Assert.NotEmpty(document.GetPage(1).GetImages());
    }

    [Fact]
    public void The_sale_date_is_printed_only_when_it_differs_from_the_issue_date()
    {
        var same = Text(InvoicePdfRenderer.Render(Model(saleDate: new DateOnly(2026, 11, 28)), logo: null));
        Assert.DoesNotContain("Sale date", same);

        var different = Text(InvoicePdfRenderer.Render(Model(saleDate: new DateOnly(2026, 11, 20)), logo: null));
        Assert.Contains("Sale date", different);
        Assert.Contains("2026-11-20", different);
    }

    [Fact]
    public void Zero_rated_and_exempt_lines_print_as_two_rows()
    {
        // Both are 0 %, and merging them would print one row whose net does not match the exempt-sales line above it.
        var model = Model(saleDate: new DateOnly(2026, 11, 28)) with
        {
            VatSummary =
            [
                new VatSummaryModel("0", 0m, 10.00m, 0m),
                new VatSummaryModel("zw", 0m, 20.00m, 0m),
            ],
            ExemptNet = 20.00m,
            ExemptionBasis = "art. 113 ust. 1",
        };

        var text = Text(InvoicePdfRenderer.Render(model, logo: null));

        Assert.Contains("10.00 PLN", text);
        Assert.Contains("20.00 PLN", text);
        Assert.Matches(@"0\s+0", text);
        Assert.Matches(@"zw\s+0", text);
    }

    [Fact]
    public void An_exempt_document_prints_its_total_and_basis()
    {
        var model = Model(saleDate: new DateOnly(2026, 11, 28)) with
        {
            ExemptNet = 20.00m,
            ExemptionBasis = "art. 113 ust. 1",
        };

        var text = Text(InvoicePdfRenderer.Render(model, logo: null));

        Assert.Contains("Exempt sales", text);
        Assert.Contains("20.00 PLN", text);
        Assert.Contains("art. 113 ust. 1", text);
    }

    [Fact]
    public void A_credit_note_names_the_invoice_it_corrects()
    {
        var model = Model(saleDate: new DateOnly(2026, 11, 28)) with
        {
            Title = "KOREKTA",
            Subtitle = "Credit note",
            Number = "KOR/2026/0001",
            CorrectsNumber = "FV/2026/0001",
        };

        var text = Text(InvoicePdfRenderer.Render(model, logo: null));

        Assert.Contains("KOR/2026/0001", text);
        Assert.Contains("Corrects invoice FV/2026/0001", text);
    }

    [Fact]
    public void A_price_change_credit_note_prints_the_old_price_the_new_price_and_the_difference()
    {
        // 3 × 20.00 lowered to 17.50 credits 3 × 2.50 = 7.50 net and 1.73 VAT.
        var model = Model(saleDate: new DateOnly(2026, 11, 28)) with
        {
            Title = "KOREKTA",
            Subtitle = "Credit note (price reduction)",
            Number = "KOR/2026/0002",
            CorrectsNumber = "FV/2026/0001",
            Lines = [new InvoiceLineModel(1, "Widget", 3m, "C62", 20.00m, 0m, 7.50m, 23m, 1.73m, 9.23m, 17.50m)],
            VatSummary = [new VatSummaryModel("23", 23m, 7.50m, 1.73m)],
            Net = 7.50m,
            Vat = 1.73m,
            Gross = 9.23m,
        };

        var text = Text(InvoicePdfRenderer.Render(model, logo: null));

        Assert.Contains("Old price", text);
        Assert.Contains("New price", text);
        Assert.Contains("Difference", text);
        Assert.Contains("20.00", text);
        Assert.Contains("17.50", text);
        Assert.Contains("2.50", text);
        Assert.Contains("price reduction", text);
    }

    [Fact]
    public void A_price_change_below_a_cent_prints_the_unit_prices_to_four_decimals()
    {
        var model = Model(saleDate: new DateOnly(2026, 11, 28)) with
        {
            Lines = [new InvoiceLineModel(1, "Widget", 1000m, "C62", 10.004m, 0m, 3.00m, 23m, 0.69m, 3.69m, 10.001m)],
        };

        var text = Text(InvoicePdfRenderer.Render(model, logo: null));

        Assert.Contains("10.004", text);
        Assert.Contains("10.001", text);
        Assert.Contains("0.003", text);
    }

    [Fact]
    public void A_document_without_a_recorded_term_prints_no_due_date_line()
    {
        // A document posted before the field existed carries no term, and the page must not invent one.
        var text = Text(InvoicePdfRenderer.Render(Model(new DateOnly(2026, 11, 28), dueDate: null), logo: null));

        Assert.DoesNotContain("Due date", text);
    }

    private static InvoiceDocumentModel Model(DateOnly saleDate) => Model(saleDate, new DateOnly(2026, 12, 12));

    private static InvoiceDocumentModel Model(DateOnly saleDate, DateOnly? dueDate) => new(
        "FAKTURA VAT",
        "Invoice",
        "FV/2026/0001",
        new DateOnly(2026, 11, 28),
        saleDate,
        dueDate,
        null,
        "PLN",
        new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc),
        new DocumentParty("Sprzedawca Łódź sp. z o.o.", "1111111111", ["ul. Prosta 1", "00-001 Warszawa"]),
        new DocumentParty("Acme sp. z o.o.", "1111111111", ["ul. Kijowska 1", "01001 Kyiv", "UA"]),
        [new InvoiceLineModel(1, "Widżet żółć їжак", 3m, "C62", 20.00m, 0m, 60.00m, 23m, 13.80m, 73.80m)],
        [new VatSummaryModel("23", 23m, 60.00m, 13.80m)],
        60.00m,
        13.80m,
        73.80m,
        0m,
        null);

    /// <summary>Every glyph of every page in drawing order: the rotated watermark is drawn letter by letter, so word grouping splits it.</summary>
    private static string Letters(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Concat(document.GetPages().SelectMany(page => page.Letters).Select(letter => letter.Value));
    }

    private static string Text(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        var text = new StringBuilder();
        foreach (var page in document.GetPages())
        {
            // PdfPig reports the glyph runs; joining the words restores the spaces the PDF expresses only by position.
            text.AppendLine(string.Join(' ', page.GetWords().Select(word => word.Text)));
        }

        return text.ToString();
    }
}
