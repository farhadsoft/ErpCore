using System.Globalization;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Infrastructure.Pdf;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>
/// The sheet of decision 185: one row per line, a count of the lines and of each unit, two signature lines on every document, and an
/// end block that never leaves the last two lines.
/// </summary>
public sealed class InvoiceSheetTests
{
    private const double PointsPerMm = 72 / 25.4;

    private static readonly int[] Counts = [1, 2, 5, 11, 21, 22];

    [Theory]
    [InlineData("AZ", "Təhvil verdi:", "Təhvil aldı:", "(ad, soyad, imza)")]
    [InlineData("UA", "Передано:", "Отримано:", "(прізвище, ім’я, підпис)")]
    [InlineData("PL", "Wydający:", "Odbierający:", "(imię, nazwisko, podpis)")]
    [InlineData("DE", "Übergeben von:", "Erhalten von:", "(Name, Unterschrift)")]
    [InlineData("US", "Handed over by:", "Received by:", "(name, signature)")]
    public void Every_document_ends_with_two_signature_lines(string country, string handedOver, string received, string hint)
    {
        var labels = InvoiceLabels.For(country);
        foreach (var isVatPayer in new[] { true, false })
        {
            var invoice = Model(labels, isVatPayer, 2);
            var priced = invoice with { Title = labels.PriceCreditTitle, Lines = [.. invoice.Lines.Select(line => line with { NewUnitPrice = 1m })] };
            foreach (var model in new[] { invoice, invoice with { IsDraft = true }, invoice with { Title = labels.ReturnCreditTitle }, priced })
            {
                using var document = Open(model);
                var text = Squash(document.GetPages().Last());

                Assert.Contains(Squash(handedOver), text);
                Assert.Contains(Squash(received), text);
                Assert.Equal(2, text.Split(Squash(hint)).Length - 1);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_last_two_lines_the_totals_and_the_signatures_never_part(bool isVatPayer)
    {
        var pages = new HashSet<int>();
        for (var count = 1; count <= 70; count++)
        {
            using var document = Open(Model(InvoiceLabels.English, isVatPayer, count));
            pages.Add(document.NumberOfPages);
            var last = Squash(document.GetPages().Last());

            foreach (var expected in new[] { $"Item{count}.", $"Item{Math.Max(1, count - 1)}.", $"{count}line", "Total:", "Handedover", "(name,signature)" })
            {
                Assert.True(last.Contains(expected, StringComparison.Ordinal), $"{count} lines: '{expected}' is not on the last page");
            }
        }

        // The loop has crossed the end of a page, else it proves nothing.
        Assert.True(pages.Count > 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_line_is_one_row_at_nine_points(bool isVatPayer)
    {
        using var document = Open(Model(InvoiceLabels.English, isVatPayer, 3));
        var page = document.GetPage(1);
        var rows = page.GetWords().Where(word => word.Text == "Item").Select(word => word.Letters[0].StartBaseLine.Y).ToList();

        Assert.Equal(3, rows.Count);
        foreach (var row in rows)
        {
            var letters = page.Letters.Where(letter => Math.Abs(letter.StartBaseLine.Y - row) < 0.5).ToList();
            Assert.All(letters.Where(letter => !string.IsNullOrWhiteSpace(letter.Value)), letter => Assert.Equal(9, letter.PointSize, 1));
            // The number of the line and its amount are both in the row of its name, at the two edges of the text.
            Assert.Equal(15 * PointsPerMm, letters.Min(letter => letter.StartBaseLine.X), 0.5);
            Assert.Equal(195 * PointsPerMm, letters.Max(letter => letter.EndBaseLine.X), 0.5);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Quantities_are_added_for_each_unit_apart(bool isVatPayer)
    {
        var model = Model(InvoiceLabels.Azerbaijani, isVatPayer, 4);
        var lines = model.Lines.ToList();
        lines[1] = lines[1] with { Quantity = 12.5m, UnitCode = "KGM" };
        lines[3] = lines[3] with { Quantity = 1000m };

        using var document = Open(model with { Lines = lines });

        Assert.Contains("4sətir·1004ədəd·12,5kq", Squash(document.GetPage(1)));
    }

    [Theory]
    [InlineData("AZ", "1 sətir|2 sətir|5 sətir|11 sətir|21 sətir|22 sətir")]
    [InlineData("UA", "1 рядок|2 рядки|5 рядків|11 рядків|21 рядок|22 рядки")]
    [InlineData("PL", "1 wiersz|2 wiersze|5 wierszy|11 wierszy|21 wierszy|22 wiersze")]
    [InlineData("DE", "1 Position|2 Positionen|5 Positionen|11 Positionen|21 Positionen|22 Positionen")]
    [InlineData("US", "1 line|2 lines|5 lines|11 lines|21 lines|22 lines")]
    public void The_count_of_lines_has_the_right_word(string country, string expected) =>
        Assert.Equal(expected.Split('|'), Counts.Select(InvoiceLabels.For(country).LineCount));

    [Theory]
    [InlineData("AZ", "Tel.:")]
    [InlineData("UA", "Тел.:")]
    [InlineData("PL", "Tel.:")]
    [InlineData("DE", "Tel.:")]
    [InlineData("US", "Phone:")]
    public void The_sellers_phone_is_printed_when_there_is_one(string country, string label)
    {
        var model = Model(InvoiceLabels.For(country), isVatPayer: true, 1);

        using var with = Open(model with { Seller = model.Seller with { Phone = "+994 12 555 01 02" } });
        using var without = Open(model);

        Assert.Contains($"{label}+994125550102", Squash(with.GetPage(1)));
        Assert.DoesNotContain(label, Squash(without.GetPage(1)));
    }

    [Fact]
    public void The_payers_rates_are_under_the_columns_they_add_up()
    {
        using var document = Open(Model(InvoiceLabels.English, isVatPayer: true, 3));

        var text = string.Join(' ', document.GetPage(1).GetWords().Select(word => word.Text));

        Assert.Contains("200.00 18% 36.00 236.00", text);
        Assert.Contains("100.00 exempt 0.00 100.00", text);
        Assert.Contains("Net total: 300.00 · VAT: 36.00 · Total: AZN 336.00", text);
    }

    // A rate that ends under "Discount, %" reads as a discount (GH #1697).
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void A_rate_is_printed_under_the_rate_column_never_under_the_discount(int rates, bool priceChange)
    {
        var model = Model(InvoiceLabels.English, isVatPayer: true, 3, withExempt: rates == 2);
        if (priceChange)
        {
            model = model with { Lines = [.. model.Lines.Select(line => line with { NewUnitPrice = 40m })] };
        }

        using var document = Open(model);
        var printed = document.GetPage(1).GetWords().Where(word => word.Text is "18%" or "exempt").ToList();

        // Three lines and one totals row for each rate, all ending at the right edge of the rate column.
        var widths = priceChange ? InvoicePdfRenderer.PriceChangeWidths : InvoicePdfRenderer.InvoiceWidths;
        var edge = (15 + widths.Take(widths.Count - 2).Sum() - 1) * PointsPerMm;
        Assert.Equal(3 + rates, printed.Count);
        Assert.All(printed, word => Assert.Equal(edge, word.Letters[^1].EndBaseLine.X, 0.5));
    }

    private static PdfDocument Open(InvoiceDocumentModel model) => PdfDocument.Open(InvoicePdfRenderer.Render(model, logo: null));

    private static string Squash(Page page) => Squash(string.Concat(page.Letters.Select(letter => letter.Value)));

    private static string Squash(string text) => string.Concat(text.Where(character => !char.IsWhiteSpace(character)));

    /// <summary>Lines at 100.00; on a payer's invoice the first is exempt and the rest carry 18 %.</summary>
    private static InvoiceDocumentModel Model(InvoiceLabels labels, bool isVatPayer, int count, bool withExempt = true)
    {
        var lines = Enumerable.Range(1, count).Select(number =>
        {
            var taxed = isVatPayer && (number > 1 || !withExempt);
            var vat = taxed ? 18m : 0m;
            var category = taxed ? VatCategory.Taxable : isVatPayer ? VatCategory.Exempt : VatCategory.NotSubject;
            return new InvoiceLineModel(number, string.Create(CultureInfo.InvariantCulture, $"Item {number}."), 2m, "C62", 50m, 0m, 100m, vat, category, vat, 100m + vat);
        }).ToList();
        var rates = lines.GroupBy(line => (line.VatPercent, line.Category))
            .Select(rate => new VatSummaryModel(rate.Key.VatPercent, rate.Key.Category, rate.Sum(line => line.Net), rate.Sum(line => line.Vat)))
            .ToList();
        return new InvoiceDocumentModel(
            labels,
            labels.InvoiceTitle,
            "FV/2026/0412",
            new DateOnly(2026, 12, 27),
            new DateOnly(2026, 12, 27),
            new DateOnly(2027, 1, 10),
            null,
            "AZN",
            new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc),
            new DocumentParty("Alfa", "1400057421", ["Nizami 1", "AZ1000 Bakı"]),
            new DocumentParty("Beta", "1400057422", ["Sahil 2", "AZ5000 Sumqayıt"]),
            lines,
            rates,
            lines.Sum(line => line.Net),
            lines.Sum(line => line.Vat),
            lines.Sum(line => line.Gross),
            isVatPayer && withExempt ? 100m : 0m,
            isVatPayer && withExempt ? "164.1.2" : null,
            isVatPayer);
    }
}
