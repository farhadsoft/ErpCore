using ErpCore.Infrastructure.Configuration;

namespace ErpCore.Api.Demo;

/// <summary>
/// What the demo company looks like in one country: its name, currency and VAT rate, and the invented customers, products and
/// warehouse. Every name and tax id here is made up; a tax id passes the country's checksum (the Parties module verifies it) and
/// belongs to nobody. <c>Demo:Locale</c> picks the profile (<c>scripts/local-up.sh --seed --locale az</c>); Polish stays the default,
/// so a seed with no locale is the one it always was.
/// </summary>
internal sealed record DemoProfile(
    string Locale,
    string Country,
    string Currency,
    string VatRate,
    string CompanyName,
    string CompanyTaxId,
    string Warehouse,
    DemoCustomer FirstCustomer,
    DemoCustomer SecondCustomer,
    string WidgetName,
    string GadgetName,
    string SampleName,
    DemoExtras Extras)
{
    public const string ConfigurationKey = "Demo:Locale";

    public const string DefaultLocale = "pl";

    /// <summary>The locales that have a demo company. English is not here: no country pack bills in USD, so it has no company to seed.</summary>
    public static IReadOnlyList<string> Locales => [.. All.Keys];

    private static readonly Dictionary<string, DemoProfile> All = new(StringComparer.Ordinal)
    {
        // A checksum-valid Polish NIP: posting a document in PL prints the seller's tax id, and refuses a company without one.
        ["pl"] = new(
            "pl", "PL", "PLN", "23",
            "Demo Sp. z o.o.", "1234563218",
            "Main warehouse",
            new("Acme Sp. z o.o.", "1111111111"),
            new("Nordic Supply LLC", "2222222222"),
            "Widget", "Gadget", "Free sample",
            new(
                [new("Baltic Wholesale Sp. z o.o."), new("Mazury Furniture Sp. z o.o."), new("Green Valley Sp. z o.o."), new("Studio Orion Sp. z o.o.")],
                ["Cable", "Bracket", "Power adapter", "Premium kit"], "Consulting hour",
                ["Vistula Components Sp. z o.o.", "Tatra Packaging Sp. z o.o.", "Odra Metal Sp. z o.o."],
                ["Retail", "Wholesale"],
                "Showroom", "ul. Przykładowa 1", "00-001", "Warszawa", "+48 00 000 00")),

        // Ten digits: the Azerbaijani VÖEN has no checksum, and a document posted in AZ prints the seller's.
        ["az"] = new(
            "az", "AZ", "AZN", "18",
            "Nümunə Ticarət MMC", "1234567891",
            "Əsas anbar",
            new("Xəzər Təchizat MMC", "2345678912"),
            new("Şəfəq Logistika MMC", "3456789123"),
            "Detal", "Cihaz", "Pulsuz nümunə",
            new(
                [new("Bakı Mətbəə MMC"), new("Qafqaz Tekstil MMC"), new("Abşeron Meyvə MMC"), new("Muğan Ticarət MMC")],
                ["Kabel", "Mötərizə", "Adapter", "Premium dəst"], "Məsləhət saatı",
                ["Kür Komponent MMC", "Xəzər Qablaşdırma MMC", "Şirvan Metal MMC"],
                ["Pərakəndə", "Topdan"],
                "Nümayiş salonu", "Nümunə küçəsi 1", "AZ1000", "Bakı", "+994 00 000 00")),

        // An 8-digit EDRPOU with its check digit, for the company and for both legal-entity customers.
        ["uk"] = new(
            "uk", "UA", "UAH", "20",
            "Демо ТОВ", "12345678",
            "Основний склад",
            new("Калина Постач ТОВ", "76543217"),
            new("Дніпро Логістик ТОВ", "24680133"),
            "Деталь", "Пристрій", "Безкоштовний зразок",
            new(
                [new("Карпати Опт ТОВ"), new("Слобожанщина Меблі ТОВ"), new("Зелена Долина ТОВ"), new("Студія Оріон ТОВ")],
                ["Кабель", "Кронштейн", "Адаптер живлення", "Преміум-набір"], "Година консультації",
                ["Дністер Компонент ТОВ", "Поділля Пакування ТОВ", "Полісся Метал ТОВ"],
                ["Роздрібний", "Гуртовий"],
                "Шоурум", "вул. Прикладна 1", "01001", "Київ", "+380 00 000 00")),

        // A German USt-IdNr is DE and nine digits with no checksum here; a document posted in DE prints the seller's, so the company has
        // one. Ledger gives a DE company its own chart on the first posting, and Catalog its 19% rate: the profile only names them.
        ["de"] = new(
            "de", "DE", "EUR", "19",
            "Demo GmbH", "DE123456789",
            "Hauptlager",
            new("Nordlicht Handels GmbH", "DE234567891"),
            new("Rheintal Logistik GmbH", "DE345678912"),
            "Bauteil", "Gerät", "Gratismuster",
            new(
                [new("Elbe Großhandel GmbH"), new("Schwarzwald Möbel GmbH"), new("Grüne Aue GmbH"), new("Studio Orion GmbH")],
                ["Kabel", "Halterung", "Netzteil", "Premium-Set"], "Beratungsstunde",
                ["Weser Komponenten GmbH", "Alpen Verpackung GmbH", "Ruhr Metall GmbH"],
                ["Einzelhandel", "Großhandel"],
                "Ausstellungsraum", "Beispielstraße 1", "10115", "Berlin", "+49 00 000 00")),
    };

    public static DemoProfile Resolve(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var locale = configuration[ConfigurationKey];
        if (string.IsNullOrWhiteSpace(locale))
        {
            locale = DefaultLocale;
        }

        return All.TryGetValue(locale.Trim().ToLowerInvariant(), out var profile)
            ? profile
            : throw new ConfigurationErrorException(
                $"{ConfigurationKey} '{locale}' has no demo company; the locales are {string.Join(", ", Locales)}.");
    }
}

/// <summary>An invented legal-entity customer: its name and the tax id of the demo country. A customer with no tax id has none on file.</summary>
internal sealed record DemoCustomer(string Name, string? TaxId = null);

/// <summary>
/// The rest of the demo company, so that every screen has shape on a first look: four more customers (no tax id on file), four more
/// goods and one service, three suppliers, a second warehouse, and the company's invented address and phone. Every name is made up and
/// every phone number is a placeholder with zeros.
/// </summary>
internal sealed record DemoExtras(
    IReadOnlyList<DemoCustomer> MoreCustomers,
    IReadOnlyList<string> MoreGoods,
    string ServiceName,
    IReadOnlyList<string> Suppliers,
    IReadOnlyList<string> PriceLists,
    string SecondWarehouse,
    string Street,
    string PostalCode,
    string City,
    string PhonePrefix);
