using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Infrastructure.Pdf;
using UglyToad.PdfPig;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>
/// The invoice speaks the language of the seller's country (GH #839). The expected words are written out here and never read from
/// the label tables, so a word that changes or goes missing in a table is seen.
/// </summary>
public sealed class InvoiceLabelsTests
{
    private static readonly string[] AllCountries = ["AZ", "UA", "PL", "DE", "US"];

    private static readonly string[] PolishWords =
        ["FAKTURA VAT", "KOREKTA", "Faktura", "Termin płatności", "Data sprzedaży", "Sprzedawca"];

    private static readonly string[] EnglishWords = ["Seller", "Buyer", "Issue date", "Due date", "Net total", "Tax ID"];

    public static TheoryData<string?, string> Countries => new()
    {
        { "AZ", "az" }, { "UA", "uk" }, { "PL", "pl" }, { "DE", "de" }, { "az", "az" }, { " AZ ", "az" },
        // UK is the country code of no seller here and the language code of Ukrainian is "uk": neither may lead to Ukrainian.
        { "UK", "en" }, { "US", "en" }, { "FR", "en" }, { "", "en" }, { null, "en" },
    };

    [Theory]
    [MemberData(nameof(Countries))]
    public void The_language_follows_the_country_code(string? country, string language) =>
        Assert.Equal(language, InvoiceLabels.For(country).Language);

    [Theory]
    [InlineData("AZ")]
    [InlineData("UA")]
    [InlineData("PL")]
    [InlineData("DE")]
    [InlineData("US")]
    public void No_word_is_empty_and_none_is_left_in_english(string country)
    {
        var labels = InvoiceLabels.For(country);
        foreach (var property in Words())
        {
            var word = (string)property.GetValue(labels)!;
            Assert.False(string.IsNullOrWhiteSpace(word), property.Name);
            // "№" is the number sign of three of the languages and a word of none.
            if (labels.Language != "en" && word != "№")
            {
                Assert.True(word != (string)property.GetValue(InvoiceLabels.English)!, $"{labels.Language} {property.Name} is English");
            }
        }
    }

    [Theory]
    [InlineData("AZ", "Hesab-faktura|№ X/1|Tarix|Satış tarixi|Son ödəniş tarixi|Satıcı|Alıcı|VÖEN:|Sıra|Malın (işin, xidmətin) adı|Miqdarı|Ölçü|vahidi|Vahidinin|Endirim|ƏDV-siz|dərəcəsi|məbləği|Yekun|ƏDV-siz cəmi|ƏDV-dən azad olunan:|ƏDV-dən azad olmanın əsası:")]
    [InlineData("UA", "Рахунок-фактура|№ X/1|Дата складання|Дата постачання|Сплатити до|Постачальник|Покупець|Податковий номер:|з/п|Найменування товару|(послуги)|К-сть|виміру|Ціна|Знижка|Сума без|Ставка|Сума ПДВ|Сума з|Разом без ПДВ|Всього|Звільнено від ПДВ:|Підстава звільнення:")]
    [InlineData("PL", "Faktura|Nr X/1|Data wystawienia|Data sprzedaży|Termin płatności|Sprzedawca|Nabywca|NIP:|Lp.|Nazwa towaru lub usługi|Ilość|J.m.|Cena|Rabat|Wartość|netto|Stawka|Kwota VAT|brutto|Razem netto|Razem do zapłaty|Sprzedaż zwolniona:|Podstawa zwolnienia:")]
    [InlineData("DE", "Rechnung|Nr. X/1|Ausstellungsdatum|Liefer-/Leistungsdatum|Zahlbar bis|Verkäufer|Käufer|Steuernummer / USt-IdNr.:|Pos.|Bezeichnung|Menge|Einheit|Einzelpreis|Rabatt|Netto|USt %|USt|Brutto|Summe netto|Umsatzsteuer|Gesamtbetrag|Steuerbefreite Umsätze:|Grund der Steuerbefreiung:")]
    [InlineData("US", "Invoice|№ X/1|Issue date|Sale date|Due date|Seller|Buyer|Tax ID:|No.|Name|Qty|Unit|Unit price|Disc.|Net|VAT %|Amount|Net total|Total|Exempt from VAT:|Basis of exemption:")]
    public void An_invoice_prints_every_word_in_its_language(string country, string words)
    {
        var labels = InvoiceLabels.For(country);
        var text = Text(Render(labels, labels.InvoiceTitle));

        foreach (var word in words.Split('|'))
        {
            Assert.Contains(word, text);
        }
    }

    [Theory]
    [InlineData("AZ", "Malın qaytarılması üzrə hesab", "Hesab-fakturaya dəqiqləşdirmə", "FV/1 nömrəli hesab-fakturaya", "Əvvəlki|Yeni|qiymət|Fərq", "QARALAMA", "yazılışdan sonra", "Önbaxış: mühasibat sənədi deyil.")]
    [InlineData("UA", "Коригувальний рахунок", "(зниження ціни)", "До рахунку-фактури № FV/1", "Попередня|Нова ціна|Різниця", "ЧЕРНЕТКА", "після проведення", "Попередній перегляд: не є бухгалтерським документом.")]
    [InlineData("PL", "Faktura korygująca", "(obniżka ceny)", "Dotyczy faktury FV/1", "korektą|korekcie|Różnica", "WERSJAROBOCZA", "po zaksięgowaniu", "Podgląd: to nie jest dokument księgowy.")]
    [InlineData("DE", "Rechnungskorrektur", "(Preisminderung)", "Zur Rechnung FV/1", "Alter|Neuer|Preis|Differenz", "ENTWURF", "nach dem Buchen", "Vorschau: kein Buchhaltungsbeleg.")]
    [InlineData("US", "Credit note", "(price reduction)", "Corrects invoice FV/1", "Old price|New price|Difference", "DRAFT", "assigned on posting", "Preview: not an accounting document.")]
    public void Credit_notes_and_drafts_are_in_the_same_language(
        string country, string returned, string priced, string corrects, string priceHeads, string watermark, string pending, string footer)
    {
        var labels = InvoiceLabels.For(country);

        var creditNote = Text(Render(labels, labels.ReturnCreditTitle, corrects: "FV/1"));
        Assert.Contains(returned, creditNote);
        Assert.Contains(corrects, creditNote);

        var priceNote = Text(Render(labels, labels.PriceCreditTitle, corrects: "FV/1", newPrice: 17.50m));
        Assert.Contains(priced, priceNote);
        foreach (var head in priceHeads.Split('|'))
        {
            Assert.Contains(head, priceNote);
        }

        var draft = Render(labels, labels.InvoiceTitle, draft: true);
        Assert.Contains(watermark, Letters(draft).Replace(" ", string.Empty, StringComparison.Ordinal));
        Assert.Contains(pending, Text(draft));
        Assert.Contains(footer, Text(draft));
        Assert.DoesNotContain("X/1", Text(draft));
    }

    [Theory]
    [InlineData("AZ")]
    [InlineData("UA")]
    [InlineData("PL")]
    [InlineData("DE")]
    [InlineData("US")]
    public void No_polish_and_no_english_word_leaks_into_another_language(string country)
    {
        var text = Text(Render(InvoiceLabels.For(country), InvoiceLabels.For(country).InvoiceTitle));

        foreach (var foreign in country == "PL" ? [] : PolishWords)
        {
            Assert.DoesNotContain(foreign, text);
        }

        if (country != "US")
        {
            foreach (var english in EnglishWords)
            {
                Assert.DoesNotContain(english, text);
            }
        }
    }

    [Fact]
    public void The_language_changes_the_words_and_no_figure()
    {
        static List<string> Figures(byte[] pdf) =>
            Text(pdf).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(word => word.Length > 4 && word.All(character => char.IsDigit(character) || character is '.' or '-'))
                .Order(StringComparer.Ordinal)
                .ToList();

        var english = Figures(Render(InvoiceLabels.English, "T", format: PaperFormatTests.English));

        Assert.Contains("73.80", english);
        Assert.Contains("2026-12-12", english);
        foreach (var country in AllCountries)
        {
            Assert.Equal(english, Figures(Render(InvoiceLabels.For(country), "T", format: PaperFormatTests.English)));
        }
    }

    [Theory]
    [InlineData("LiberationSans-Regular.ttf")]
    [InlineData("LiberationSans-Bold.ttf")]
    public void Both_fonts_have_every_character_of_every_word(string font)
    {
        var assembly = typeof(InvoiceLabels).Assembly;
        var name = assembly.GetManifestResourceNames().Single(resource => resource.EndsWith("." + font, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var covered = Covered(buffer.ToArray());

        var missing = AllCountries
            .SelectMany(country => Words().Select(property => (string)property.GetValue(InvoiceLabels.For(country))!))
            .SelectMany(word => word)
            .Where(character => !covered(character))
            .Distinct()
            .ToList();

        Assert.Empty(missing);
    }

    private static IEnumerable<PropertyInfo> Words() =>
        typeof(InvoiceLabels).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.PropertyType == typeof(string) && property.Name != nameof(InvoiceLabels.Language));

    /// <summary>Which characters of the basic plane the font maps to a glyph, read from its format 4 <c>cmap</c> table.</summary>
    private static Func<char, bool> Covered(byte[] font)
    {
        ushort U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(at));
        uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(at));

        var record = Enumerable.Range(0, U16(4)).Select(index => 12 + (index * 16))
            .Single(at => Encoding.ASCII.GetString(font, at, 4) == "cmap");
        var cmap = (int)U32(record + 8);
        var table = Enumerable.Range(0, U16(cmap + 2))
            .Select(index => cmap + (int)U32(cmap + 8 + (index * 8)))
            .First(at => U16(at) == 4);
        var segments = U16(table + 6) / 2;
        var ends = table + 14;
        var starts = ends + (segments * 2) + 2;
        var deltas = starts + (segments * 2);
        var offsets = deltas + (segments * 2);

        return character =>
        {
            for (var index = 0; index < segments; index++)
            {
                var start = U16(starts + (index * 2));
                if (character < start || character > U16(ends + (index * 2)))
                {
                    continue;
                }

                var delta = U16(deltas + (index * 2));
                var offset = U16(offsets + (index * 2));
                if (offset == 0)
                {
                    return (ushort)(character + delta) != 0;
                }

                return U16(offsets + (index * 2) + offset + ((character - start) * 2)) != 0;
            }

            return false;
        };
    }

    private static byte[] Render(InvoiceLabels labels, string title, string? corrects = null, decimal? newPrice = null, bool draft = false, string? format = null) =>
        InvoicePdfRenderer.Render(
            new InvoiceDocumentModel(
                labels,
                title,
                "X/1",
                new DateOnly(2026, 11, 28),
                new DateOnly(2026, 11, 20),
                new DateOnly(2026, 12, 12),
                corrects,
                "AZN",
                new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc),
                new DocumentParty("Alfa", "111", ["Küçə 1"]),
                new DocumentParty("Beta", "222", ["Küçə 2"]),
                [new InvoiceLineModel(1, "Widget", 3m, "C62", 20.00m, 0m, 60.00m, 23m, VatCategory.Taxable, 13.80m, 73.80m, newPrice)],
                [new VatSummaryModel(23m, VatCategory.Taxable, 60.00m, 13.80m)],
                60.00m,
                13.80m,
                73.80m,
                60.00m,
                "art. 1",
                IsVatPayer: true,
                IsDraft: draft,
                DisplayFormat: format),
            logo: null);

    private static string Letters(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Concat(document.GetPages().SelectMany(page => page.Letters).Select(letter => letter.Value));
    }

    private static string Text(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join('\n', document.GetPages().Select(page => string.Join(' ', page.GetWords().Select(word => word.Text))));
    }
}
