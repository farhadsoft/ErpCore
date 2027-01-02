using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Infrastructure.Pdf;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>
/// The longer words of the other languages fit the page (GH #839): no head word or large number is wider than its column, no
/// letter prints over another or past the margin, and the draft watermark lies whole on the page.
/// </summary>
public sealed class InvoiceLayoutTests
{
    private const double PointsPerCm = 72 / 2.54;
    private static readonly string[] UnitCodes = ["C62", "KGM", "GRM", "LTR", "MTR", "MTK", "HUR", "DAY", "SET", "KMT", "XBX", "XPK", "XRO"];

    private const string LongName =
        "Großküchenkühlanlageninstallationsdienstleistungspauschale with a long description that has to wrap onto a second and a third " +
        "line so that the figures below it move down the page together with it, never over it";

    public static TheoryData<string> Countries => ["AZ", "UA", "PL", "DE", "US"];

    public static TheoryData<string, bool> CountriesAndStatuses => new()
    {
        { "AZ", true }, { "UA", true }, { "PL", true }, { "DE", true }, { "US", true },
        { "AZ", false }, { "UA", false }, { "PL", false }, { "DE", false }, { "US", false },
    };

    /// <summary>
    /// Ordinary sums keep 9 pt and every head at least 7 pt in every language. A larger sum shrinks its own column, which
    /// <see cref="No_letter_prints_over_another_or_past_the_margin"/> proves with the largest ones.
    /// </summary>
    [Theory]
    [MemberData(nameof(Countries))]
    public void Every_head_word_and_ordinary_number_fits_its_column(string country)
    {
        var labels = InvoiceLabels.For(country);
        string[] rates = ["23%", .. labels.ExemptRate.Split(' '), .. labels.NotSubjectRate.Split(' ')];
        string[] units = [.. UnitCodes.Select(labels.UnitName)];
        (string Head, string[] Values)[] first = [(labels.LineNo, ["999"]), (labels.Name, []), (labels.Quantity, ["9 999"]), (labels.Unit, units)];
        (string Head, string[] Values)[] prices = [(labels.OldPrice, ["9 999,99"]), (labels.NewPrice, ["9 999,99"]), (labels.Difference, ["9 999,99"])];
        (string Head, string[] Values) discount = (labels.Discount, ["99,99"]);
        (string Head, string[] Values)[] payer = [discount, (labels.Net, ["99 999,99"]), (labels.VatRate, rates), (labels.VatAmount, ["9 999,99"]), (labels.Gross, ["99 999,99"])];
        (string Head, string[] Values)[] nonPayer = [discount, (labels.NonPayerAmount, ["99 999,99"])];

        // Measuring reads the process-wide font caches that a render in another test class fills.
        using var alone = InvoicePdfRenderer.Gate.EnterScope();
        EmbeddedFontResolver.Register();
        foreach (var (columns, widths) in new[]
        {
            (first.Append((labels.UnitPrice, ["99 999,99"])).Concat(payer).ToList(), InvoicePdfRenderer.InvoiceWidths),
            (first.Concat(prices).Concat(payer).ToList(), InvoicePdfRenderer.PriceChangeWidths),
            (first.Append((labels.NonPayerUnitPrice, ["99 999,99"])).Concat(nonPayer).ToList(), InvoicePdfRenderer.NonPayerInvoiceWidths),
            (first.Concat(prices).Concat(nonPayer).ToList(), InvoicePdfRenderer.NonPayerPriceChangeWidths),
        })
        {
            Assert.Equal(columns.Count, widths.Count);
            Assert.Equal(180, widths.Sum(), 6);
            for (var index = 0; index < columns.Count; index++)
            {
                var room = widths[index] - (index == 0 || index == columns.Count - 1 ? 1 : 2);
                foreach (var word in columns[index].Head.Split(' '))
                {
                    Assert.True(PaperText.WidthMm(word, 7, bold: true) <= room, $"{labels.Language}: '{word}' is wider than its column");
                }

                foreach (var value in columns[index].Values)
                {
                    Assert.True(PaperText.WidthMm(value, 9) <= room, $"{labels.Language}: {value} is wider than the '{columns[index].Head}' column");
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void No_letter_prints_over_another_or_past_the_margin(string country)
    {
        foreach (var (priceChange, isVatPayer) in new[] { (false, true), (true, true), (false, false), (true, false) })
        {
            var labels = InvoiceLabels.For(country);
            using var document = PdfDocument.Open(Render(labels, priceChange, draft: false, isVatPayer: isVatPayer));
            foreach (var page in document.GetPages())
            {
                var letters = page.Letters.Where(letter => !string.IsNullOrWhiteSpace(letter.Value)).ToList();
                Assert.All(letters, letter => Assert.InRange(letter.StartBaseLine.X, (1.5 * PointsPerCm) - 0.5, page.Width));
                Assert.All(letters, letter => Assert.InRange(letter.EndBaseLine.X, 0, page.Width - (1.5 * PointsPerCm) + 0.5));
                Assert.Empty(Overlaps(letters));
            }
        }
    }

    [Theory]
    [MemberData(nameof(CountriesAndStatuses))]
    public void The_draft_watermark_lies_whole_on_the_page(string country, bool isVatPayer)
    {
        var labels = InvoiceLabels.For(country);
        using var document = PdfDocument.Open(Render(labels, priceChange: false, draft: true, isVatPayer: isVatPayer));

        Assert.EndsWith(labels.DraftWatermark, document.Information.Title, StringComparison.Ordinal);
        foreach (var page in document.GetPages())
        {
            var watermark = page.Letters.Where(letter => letter.PointSize > 50).ToList();
            Assert.Equal(labels.DraftWatermark, string.Concat(watermark.Select(letter => letter.Value)));
            foreach (var letter in watermark)
            {
                var box = letter.BoundingBox;
                foreach (var corner in new[] { box.BottomLeft, box.BottomRight, box.TopLeft, box.TopRight })
                {
                    Assert.InRange(corner.X, 20, page.Width - 20);
                    Assert.InRange(corner.Y, 20, page.Height - 20);
                }
            }

            // Only the long Polish word has to shrink to fit the diagonal.
            var size = watermark[0].PointSize;
            Assert.InRange(size, country == "PL" ? 70 : 95.5, country == "PL" ? 90 : 96.5);
        }
    }

    [Theory]
    [InlineData("DE", true)]
    [InlineData("PL", false)]
    public void A_sale_date_equal_to_the_issue_date_is_printed_only_on_a_German_invoice(string country, bool printed)
    {
        var labels = InvoiceLabels.For(country);
        using var document = PdfDocument.Open(Render(labels, priceChange: false, draft: false, saleDate: new DateOnly(2026, 11, 28)));

        var text = string.Concat(document.GetPages().SelectMany(page => page.Letters).Select(letter => letter.Value)).Replace(" ", "");

        Assert.Equal(printed, text.Contains(labels.SaleDate.Replace(" ", ""), StringComparison.Ordinal));
    }

    [Fact]
    public void The_page_line_separates_the_number_from_the_page_count()
    {
        using var document = PdfDocument.Open(Render(InvoiceLabels.English, priceChange: false, draft: false));

        Assert.Contains("FV/2026/0002·1/1", string.Concat(document.GetPage(1).Letters.Select(letter => letter.Value)).Replace(" ", ""));
    }

    [Theory]
    [InlineData("AZ", "Seriya:Qara-7")]
    [InlineData("UA", "Серія:Qara-7")]
    [InlineData("PL", "Seria:Qara-7")]
    [InlineData("DE", "Serie:Qara-7")]
    [InlineData("US", "Series:Qara-7")]
    public void A_line_with_a_series_prints_it_under_the_name_and_a_line_without_one_prints_no_word(string country, string printed)
    {
        var labels = InvoiceLabels.For(country);

        using var with = PdfDocument.Open(Render(labels, priceChange: false, draft: false, series: "Qara-7"));
        using var without = PdfDocument.Open(Render(labels, priceChange: false, draft: false));

        Assert.Contains(printed, Text(with));
        Assert.DoesNotContain(printed[..printed.IndexOf(':')] + ":", Text(without));
    }

    private static string Text(PdfDocument document) =>
        string.Concat(document.GetPages().SelectMany(page => page.Letters).Select(letter => letter.Value)).Replace(" ", "");

    /// <summary>Writes the sample PDFs to look at by eye, only when a folder is named; CI names none.</summary>
    [Fact]
    public void Sample_documents_are_written_when_a_folder_is_named()
    {
        var folder = Environment.GetEnvironmentVariable("ERPCORE_INVOICE_SAMPLES");
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        Directory.CreateDirectory(folder);
        foreach (var country in new[] { "AZ", "UA", "PL", "DE", "US" })
        {
            var labels = InvoiceLabels.For(country);
            foreach (var (name, bytes) in new[]
            {
                ("invoice", Render(labels, priceChange: false, draft: false)),
                ("return", Render(labels, priceChange: false, draft: false, title: labels.ReturnCreditTitle, corrects: "FV/2026/0001")),
                ("price-change", Render(labels, priceChange: true, draft: false, title: labels.PriceCreditTitle, corrects: "FV/2026/0001")),
                ("draft", Render(labels, priceChange: false, draft: true)),
                ("non-payer-invoice", Render(labels, priceChange: false, draft: false, isVatPayer: false)),
                ("non-payer-price-change", Render(labels, priceChange: true, draft: false, title: labels.PriceCreditTitle, corrects: "FV/2026/0001", isVatPayer: false)),
                ("non-payer-draft", Render(labels, priceChange: false, draft: true, isVatPayer: false)),
            })
            {
                File.WriteAllBytes(Path.Combine(folder, $"{labels.Language}-{name}.pdf"), bytes);
            }
        }
    }

    [Fact]
    public void Documents_rendered_at_the_same_time_look_like_documents_rendered_alone()
    {
        const int Threads = 24;
        const int Rounds = 8;
        using var start = new Barrier(Threads);
        var rendered = new (bool PriceChange, string Letters)[Threads * Rounds];
        var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        var threads = Enumerable.Range(0, Threads).Select(thread => new Thread(() =>
        {
            start.SignalAndWait();
            for (var round = 0; round < Rounds; round++)
            {
                try
                {
                    var priceChange = thread % 2 == 0;
                    rendered[(thread * Rounds) + round] = (priceChange, Positions(Render(InvoiceLabels.For("UA"), priceChange, draft: false)));
                }
                catch (Exception exception)
                {
                    failures.Enqueue(exception);
                }
            }
        })).ToList();
        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());

        Assert.Empty(failures);
        var invoice = Positions(Render(InvoiceLabels.For("UA"), priceChange: false, draft: false));
        var priceNote = Positions(Render(InvoiceLabels.For("UA"), priceChange: true, draft: false));
        Assert.Equal(0, rendered.Count(one => one.Letters != (one.PriceChange ? priceNote : invoice)));
    }

    private static string Positions(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join('|', document.GetPages().SelectMany(page => page.Letters)
            .Select(letter => FormattableString.Invariant($"{letter.Value}{letter.StartBaseLine.X:F1},{letter.StartBaseLine.Y:F1}")));
    }

    private static List<string> Overlaps(List<Letter> letters)
    {
        var overlaps = new List<string>();
        foreach (var line in letters.GroupBy(letter => Math.Round(letter.StartBaseLine.Y, 1)))
        {
            var ordered = line.OrderBy(letter => letter.StartBaseLine.X).ToList();
            for (var index = 1; index < ordered.Count; index++)
            {
                if (ordered[index].StartBaseLine.X < ordered[index - 1].EndBaseLine.X - 0.5)
                {
                    overlaps.Add($"{ordered[index - 1].Value}{ordered[index].Value} at {ordered[index].StartBaseLine}");
                }
            }
        }

        return overlaps;
    }

    private static byte[] Render(InvoiceLabels labels, bool priceChange, bool draft, string? title = null, string? corrects = null, DateOnly? saleDate = null, bool isVatPayer = true, string? series = null)
    {
        decimal? newPrice = priceChange ? 0.0001m : null;
        return InvoicePdfRenderer.Render(
            new InvoiceDocumentModel(
                labels,
                title ?? labels.InvoiceTitle,
                "FV/2026/0002",
                new DateOnly(2026, 11, 28),
                saleDate ?? new DateOnly(2026, 11, 20),
                new DateOnly(2026, 12, 12),
                corrects,
                "AZN",
                new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc),
                new DocumentParty("Alfa Ticarət MMC", "1400057421", ["Nizami küçəsi 1", "AZ1000 Bakı"]),
                new DocumentParty("Gemeinschaftsverpflegungsbetriebsgesellschaft", "DE123456789", ["Hauptstraße 2", "10115 Berlin", "DE"]),
                [
                    new InvoiceLineModel(1, LongName, 9999m, "C62", 9999.9999m, 99.99m, 99999.99m, 23m, VatCategory.Taxable, 22999.99m, 99999.99m, newPrice),
                    new InvoiceLineModel(2, "Widget", 3m, "C62", 20.00m, 0m, 60.00m, 0m, VatCategory.NotSubject, 0m, 60.00m, newPrice, series),
                ],
                [new VatSummaryModel(0m, VatCategory.Exempt, 60.00m, 0m), new VatSummaryModel(23m, VatCategory.Taxable, 99999.99m, 22999.99m)],
                100059.99m,
                22999.99m,
                123059.98m,
                60.00m,
                "art. 43 ust. 1",
                isVatPayer,
                draft),
            logo: null);
    }
}
