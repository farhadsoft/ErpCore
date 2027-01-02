using System.Text;
using ErpCore.Modules.Catalog.Contracts;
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
        Assert.Contains("DRAFT", Letters(pdf));
        Assert.Contains("assigned on posting", text);
        Assert.Contains("not an accounting document", text);
        Assert.DoesNotContain("FV/2026/0001", text);
        Assert.Contains("№ assigned", text);
        using var document = PdfDocument.Open(pdf);
        Assert.DoesNotContain("FV/2026/0001", document.Information.Title ?? string.Empty);
        Assert.Contains("73.80", text);
    }

    [Fact]
    public void A_posted_document_carries_no_draft_marks()
    {
        var pdf = InvoicePdfRenderer.Render(Model(saleDate: new DateOnly(2026, 11, 28)), logo: null);
        var text = Text(pdf);

        Assert.DoesNotContain("DRAFT", Letters(pdf));
        Assert.DoesNotContain("assigned on posting", text);
        Assert.DoesNotContain("accounting document", text);
        Assert.Contains("№ FV/2026/0001", text);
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
                new VatSummaryModel(0m, VatCategory.Taxable, 10.00m, 0m),
                new VatSummaryModel(0m, VatCategory.Exempt, 20.00m, 0m),
            ],
            ExemptNet = 20.00m,
            ExemptionBasis = "art. 113 ust. 1",
        };

        var text = Text(InvoicePdfRenderer.Render(model, logo: null));

        Assert.Contains("10.00", text);
        Assert.Contains("Exempt from VAT: PLN 20.00", text);
        Assert.Matches(@"10\.00\s+0%", text);
        Assert.Matches(@"20\.00\s+exempt", text);
    }

    [Theory]
    [InlineData("AZ", "ədəd|kq|q|l|m|m²|saat|gün|dəst|km|qutu|paket|rulon")]
    [InlineData("UA", "шт.|кг|г|л|м|м²|год|дн.|компл.|км|кор.|уп.|рул.")]
    [InlineData("PL", "szt.|kg|g|l|m|m²|godz.|dn.|kpl.|km|pud.|opak.|rol.")]
    [InlineData("DE", "Stk.|kg|g|l|m|m²|Std.|Tag|Satz|km|Box|Pck.|Rolle")]
    [InlineData("US", "pcs|kg|g|l|m|m²|h|day|set|km|box|pack|roll")]
    public void Every_unit_prints_as_a_word_and_an_unknown_code_as_it_is(string country, string words)
    {
        string[] codes = ["C62", "KGM", "GRM", "LTR", "MTR", "MTK", "HUR", "DAY", "SET", "KMT", "XBX", "XPK", "XRO"];
        var labels = InvoiceLabels.For(country);

        Assert.Equal(words.Split('|'), codes.Select(labels.UnitName));
        Assert.Equal("XYZ", labels.UnitName("XYZ"));

        var text = Text(InvoicePdfRenderer.Render(Model(new DateOnly(2026, 11, 28)) with { Labels = labels }, logo: null));
        Assert.DoesNotContain("C62", text);
        Assert.Contains(words.Split('|')[0], text);
    }

    [Theory]
    [InlineData("AZ", VatCategory.Exempt, "azad")]
    [InlineData("AZ", VatCategory.NotSubject, "cəlb olunmur")]
    [InlineData("UA", VatCategory.Exempt, "звільн.")]
    [InlineData("UA", VatCategory.NotSubject, "не об’єкт")]
    [InlineData("PL", VatCategory.Exempt, "zw")]
    [InlineData("PL", VatCategory.NotSubject, "np")]
    [InlineData("DE", VatCategory.Exempt, "befreit")]
    [InlineData("DE", VatCategory.NotSubject, "nicht stb.")]
    [InlineData("US", VatCategory.Exempt, "exempt")]
    [InlineData("US", VatCategory.NotSubject, "not subject")]
    public void A_rate_with_no_tax_prints_as_words_by_its_category(string country, VatCategory category, string words)
    {
        var model = Model(new DateOnly(2026, 11, 28)) with
        {
            Labels = InvoiceLabels.For(country),
            DisplayFormat = PaperFormatTests.English,
            Lines = [new InvoiceLineModel(1, "Widget", 3m, "C62", 20.00m, 0m, 60.00m, 0m, category, 0m, 60.00m)],
            VatSummary = [new VatSummaryModel(0m, category, 60.00m, 0m)],
        };

        var text = Text(InvoicePdfRenderer.Render(model, logo: null)).ReplaceLineEndings(" ");

        // The rate column may wrap, so its words are looked for one by one.
        foreach (var word in words.Split(' '))
        {
            Assert.Contains(word, text);
        }

        // The totals row: the net, the rate in its own column (a second word wraps under the first), the tax and the gross.
        var parts = words.Split(' ', 2);
        Assert.Contains(string.Join(' ', ["60.00", parts[0], "0.00", "60.00", .. parts.Skip(1)]), text);
        Assert.DoesNotContain("0%", text);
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

        Assert.Contains("Exempt from VAT: PLN 20.00", text);
        Assert.Contains("art. 113 ust. 1", text);
    }

    [Fact]
    public void A_credit_note_names_the_invoice_it_corrects()
    {
        var model = Model(saleDate: new DateOnly(2026, 11, 28)) with
        {
            Title = "Credit note",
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
            Title = "Credit note (price reduction)",
            Number = "KOR/2026/0002",
            CorrectsNumber = "FV/2026/0001",
            Lines = [new InvoiceLineModel(1, "Widget", 3m, "C62", 20.00m, 0m, 7.50m, 23m, VatCategory.Taxable, 1.73m, 9.23m, 17.50m)],
            VatSummary = [new VatSummaryModel(23m, VatCategory.Taxable, 7.50m, 1.73m)],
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
            Lines = [new InvoiceLineModel(1, "Widget", 1000m, "C62", 10.004m, 0m, 3.00m, 23m, VatCategory.Taxable, 0.69m, 3.69m, 10.001m)],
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

    [Fact]
    public void The_column_heads_repeat_on_every_page_of_a_long_document()
    {
        var one = new InvoiceLineModel(1, "Widget", 1m, "C62", 1.00m, 0m, 1.00m, 23m, VatCategory.Taxable, 0.23m, 1.23m);
        var model = Model(saleDate: new DateOnly(2026, 11, 28)) with
        {
            Lines = [.. Enumerable.Range(1, 80).Select(number => one with { LineNo = number })],
        };

        using var document = PdfDocument.Open(InvoicePdfRenderer.Render(model, logo: null));

        Assert.True(document.NumberOfPages > 1);
        foreach (var page in document.GetPages().Where(page => page.Text.Contains("Widget", StringComparison.Ordinal)))
        {
            Assert.Contains("Unit price", string.Join(' ', page.GetWords().Select(word => word.Text)));
        }
    }

    [Theory]
    [MemberData(nameof(VatWords))]
    public void A_non_payers_document_names_no_vat_net_or_gross(string country, string forbidden)
    {
        var labels = InvoiceLabels.For(country);
        var invoice = NonPayer(labels);
        foreach (var (name, model) in new[]
        {
            ("invoice", invoice),
            ("draft", invoice with { IsDraft = true }),
            ("return note", invoice with { Title = labels.ReturnCreditTitle, CorrectsNumber = "FV/2026/0001" }),
            ("price note", NonPayerPriceNote(labels)),
        })
        {
            var text = Squash(Letters(InvoicePdfRenderer.Render(model, logo: null)));
            foreach (var word in forbidden.Split('|'))
            {
                Assert.False(text.Contains(word, StringComparison.Ordinal), $"{labels.Language} {name} prints '{word}': {text}");
            }
        }
    }

    [Theory]
    [InlineData("AZ", "Yekun məbləğ", "Vahidinin satış qiyməti", "VÖEN")]
    [InlineData("UA", "Всього", "Ціна", "Податковий номер")]
    [InlineData("PL", "Razem do zapłaty", "Cena jedn.", "NIP")]
    [InlineData("DE", "Gesamtbetrag", "Einzelpreis", "Steuernummer")]
    [InlineData("US", "Total", "Unit price", "Tax ID")]
    public void A_non_payers_invoice_prints_every_line_amount_and_one_total(string country, string total, string unitPrice, string taxId)
    {
        var text = Squash(Letters(InvoicePdfRenderer.Render(NonPayer(InvoiceLabels.For(country)), logo: null)));

        Assert.Contains("60.00", text);
        Assert.Contains("13.50", text);
        // In Azerbaijani the amount column and the total have the same words, so the label is looked for with its sum.
        Assert.Contains(Squash($"{total}: PLN 73.50"), text);
        Assert.Contains(Squash($"{unitPrice} (PLN)"), text);
        Assert.Contains(Squash($"{taxId}: 1111111111"), text);
    }

    [Fact]
    public void A_non_payers_price_note_prints_the_prices_the_difference_and_the_amount()
    {
        var text = Squash(Letters(InvoicePdfRenderer.Render(NonPayerPriceNote(InvoiceLabels.English), logo: null)));

        foreach (var word in new[] { "Oldprice", "Newprice", "Difference", "Amount", "20.00", "17.50", "2.50", "Total:PLN7.50" })
        {
            Assert.Contains(word, text);
        }
    }

    [Fact]
    public void A_non_payers_document_prints_no_exemption()
    {
        var model = NonPayer(InvoiceLabels.English) with { ExemptNet = 41.17m, ExemptionBasis = "art. 113 ust. 1" };

        var text = Text(InvoicePdfRenderer.Render(model, logo: null));

        Assert.DoesNotContain("41.17", text);
        Assert.DoesNotContain("art. 113", text);
        Assert.DoesNotContain("xempt", text);
    }

    /// <summary>The words are written out, not taken from the label table: "zw" is inside "Nazwa", and "Yekun məbləğ" is on both documents.</summary>
    public static TheoryData<string, string> VatWords => new()
    {
        { "AZ", "ƏDV|cəlb" },
        { "UA", "ПДВ" },
        { "PL", "VAT|netto|brutto" },
        { "DE", "Netto|netto|Brutto|brutto|USt|Umsatzsteuer|Steuersatz|Steuerbetrag" },
        { "US", "VAT|Net|Gross" },
    };

    private static InvoiceDocumentModel NonPayer(InvoiceLabels labels) => Model(new DateOnly(2026, 11, 28)) with
    {
        Labels = labels,
        DisplayFormat = PaperFormatTests.English,
        Title = labels.InvoiceTitle,
        Lines =
        [
            new InvoiceLineModel(1, "Widget", 3m, "C62", 20.00m, 0m, 60.00m, 0m, VatCategory.NotSubject, 0m, 60.00m),
            new InvoiceLineModel(2, "Bolt", 1m, "C62", 13.50m, 0m, 13.50m, 0m, VatCategory.NotSubject, 0m, 13.50m),
        ],
        VatSummary = [new VatSummaryModel(0m, VatCategory.NotSubject, 73.50m, 0m)],
        Net = 73.50m,
        Vat = 0m,
        Gross = 73.50m,
        IsVatPayer = false,
    };

    private static InvoiceDocumentModel NonPayerPriceNote(InvoiceLabels labels) => NonPayer(labels) with
    {
        Title = labels.PriceCreditTitle,
        CorrectsNumber = "FV/2026/0001",
        Lines = [new InvoiceLineModel(1, "Widget", 3m, "C62", 20.00m, 0m, 7.50m, 0m, VatCategory.NotSubject, 0m, 7.50m, 17.50m)],
        VatSummary = [new VatSummaryModel(0m, VatCategory.NotSubject, 7.50m, 0m)],
        Net = 7.50m,
        Gross = 7.50m,
    };

    private static string Squash(string text) => string.Concat(text.Where(character => !char.IsWhiteSpace(character)));

    private static InvoiceDocumentModel Model(DateOnly saleDate) => Model(saleDate, new DateOnly(2026, 12, 12));

    private static InvoiceDocumentModel Model(DateOnly saleDate, DateOnly? dueDate) => new(
        InvoiceLabels.English,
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
        [new InvoiceLineModel(1, "Widżet żółć їжак", 3m, "C62", 20.00m, 0m, 60.00m, 23m, VatCategory.Taxable, 13.80m, 73.80m)],
        [new VatSummaryModel(23m, VatCategory.Taxable, 60.00m, 13.80m)],
        60.00m,
        13.80m,
        73.80m,
        0m,
        null,
        IsVatPayer: true);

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
