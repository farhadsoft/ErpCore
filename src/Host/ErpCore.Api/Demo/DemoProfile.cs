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
    string SampleName)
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
            "Widget", "Gadget", "Free sample"),

        // Ten digits: the Azerbaijani VÖEN has no checksum, and a document posted in AZ prints the seller's.
        ["az"] = new(
            "az", "AZ", "AZN", "18",
            "Nümunə Ticarət MMC", "1234567891",
            "Əsas anbar",
            new("Xəzər Təchizat MMC", "2345678912"),
            new("Şəfəq Logistika MMC", "3456789123"),
            "Detal", "Cihaz", "Pulsuz nümunə"),

        // An 8-digit EDRPOU with its check digit, for the company and for both legal-entity customers.
        ["uk"] = new(
            "uk", "UA", "UAH", "20",
            "Демо ТОВ", "12345678",
            "Основний склад",
            new("Калина Постач ТОВ", "76543217"),
            new("Дніпро Логістик ТОВ", "24680133"),
            "Деталь", "Пристрій", "Безкоштовний зразок"),

        // A German USt-IdNr is DE and nine digits with no checksum here; a document posted in DE prints the seller's, so the company has
        // one. Ledger gives a DE company its own chart on the first posting, and Catalog its 19% rate: the profile only names them.
        ["de"] = new(
            "de", "DE", "EUR", "19",
            "Demo GmbH", "DE123456789",
            "Hauptlager",
            new("Nordlicht Handels GmbH", "DE234567891"),
            new("Rheintal Logistik GmbH", "DE345678912"),
            "Bauteil", "Gerät", "Gratismuster"),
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

/// <summary>An invented legal-entity customer: its name and the tax id of the demo country.</summary>
internal sealed record DemoCustomer(string Name, string TaxId);
