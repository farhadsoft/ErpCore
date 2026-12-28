using System.Collections.Concurrent;
using System.Globalization;

namespace ErpCore.Api.Pages;

/// <summary>One option of a list on the sign-up page.</summary>
internal sealed record SignUpChoice(string Code, string Label);

/// <summary>A list of the sign-up page: what is picked most, then every other code.</summary>
internal sealed record SignUpList(IReadOnlyList<SignUpChoice> First, IReadOnlyList<SignUpChoice> Rest);

/// <summary>
/// The countries and currencies of the sign-up page: all of them, so that a company of any country can sign up (decision 181).
/// Names come from the runtime in the page's language, in English where it has none there.
/// </summary>
internal static class SignUpChoices
{
    private static readonly string[] FirstCountries = ["AZ", "PL", "UA", "DE"];
    private static readonly string[] FirstCurrencies = ["AZN", "PLN", "UAH", "EUR", "USD"];

    /// <summary>ISO 3166-1 alpha-2.</summary>
    private const string CountryCodes =
        "AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BQ BR BS BT BV BW BY BZ " +
        "CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR " +
        "GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP " +
        "KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ " +
        "NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS RU RW " +
        "SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ " +
        "UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS YE YT ZA ZM ZW";

    /// <summary>ISO 4217 money in use. Funds, metals and test codes are left out: no company keeps its books in them.</summary>
    private const string CurrencyCodes =
        "AED AFN ALL AMD AOA ARS AUD AWG AZN BAM BBD BDT BHD BIF BMD BND BOB BRL BSD BTN BWP BYN BZD CAD CDF CHF CLP CNY COP CRC CUP CVE CZK " +
        "DJF DKK DOP DZD EGP ERN ETB EUR FJD FKP GBP GEL GHS GIP GMD GNF GTQ GYD HKD HNL HTG HUF IDR ILS INR IQD IRR ISK JMD JOD JPY " +
        "KES KGS KHR KMF KPW KRW KWD KYD KZT LAK LBP LKR LRD LSL LYD MAD MDL MGA MKD MMK MNT MOP MRU MUR MVR MWK MXN MYR MZN " +
        "NAD NGN NIO NOK NPR NZD OMR PAB PEN PGK PHP PKR PLN PYG QAR RON RSD RUB RWF SAR SBD SCR SDG SEK SGD SHP SLE SOS SRD SSP STN SVC SYP SZL " +
        "THB TJS TMT TND TOP TRY TTD TWD TZS UAH UGX USD UYU UZS VED VES VND VUV WST XAF XCD XCG XOF XPF YER ZAR ZMW ZWG";

    /// <summary>English names for money that no country's data of the runtime may name (second currencies, new codes).</summary>
    private static readonly Dictionary<string, string> OtherCurrencyNames = new(StringComparer.Ordinal)
    {
        ["LSL"] = "Lesotho Loti",
        ["SVC"] = "Salvadoran Colón",
        ["VED"] = "Venezuelan Digital Bolívar",
        ["VES"] = "Venezuelan Bolívar",
        ["XCG"] = "Caribbean Guilder",
        ["ZWG"] = "Zimbabwe Gold",
    };

    private static readonly ConcurrentDictionary<string, SignUpList> CountryLists = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, SignUpList> CurrencyLists = new(StringComparer.Ordinal);

    /// <summary>The countries by name, in the order of the page's language.</summary>
    public static SignUpList Countries(string language) => CountryLists.GetOrAdd(language, static language =>
    {
        var byName = StringComparer.Create(CultureInfo.GetCultureInfo(language), ignoreCase: false);
        var all = CountryCodes.Split(' ').ToDictionary(code => code, code => new SignUpChoice(code, CountryName(language, code)), StringComparer.Ordinal);

        return new SignUpList(
            [.. FirstCountries.Select(code => all[code])],
            [.. all.Values.Where(choice => !FirstCountries.Contains(choice.Code)).OrderBy(choice => choice.Label, byName)]);
    });

    /// <summary>The currencies by code; the label starts with it, so typing a code in the list finds it.</summary>
    public static SignUpList Currencies(string language) => CurrencyLists.GetOrAdd(language, static language =>
    {
        var names = CurrencyNames(language);
        var english = CurrencyNames("en");
        SignUpChoice Choice(string code) =>
            new(code, (names.GetValueOrDefault(code) ?? english.GetValueOrDefault(code) ?? OtherCurrencyNames.GetValueOrDefault(code)) is { } name
                ? $"{code} — {name}"
                : code);

        return new SignUpList(
            [.. FirstCurrencies.Select(Choice)],
            [.. CurrencyCodes.Split(' ').Where(code => !FirstCurrencies.Contains(code)).Select(Choice)]);
    });

    /// <summary>
    /// A country seen in the page's language. Azerbaijani needs its script said: without it the runtime takes the script
    /// people of that country write it in, and answers in Cyrillic (Russia) or with English names (Iran, Iraq).
    /// </summary>
    private static RegionInfo Region(string language, string code) => new(language == "az" ? $"az-Latn-{code}" : $"{language}-{code}");

    /// <summary>The runtime gives the code back where it has no name.</summary>
    private static string CountryName(string language, string code)
    {
        var name = Region(language, code).NativeName;
        return name == code ? new RegionInfo($"en-{code}").NativeName : name;
    }

    /// <summary>The runtime names a currency only through a country that uses it.</summary>
    private static Dictionary<string, string> CurrencyNames(string language)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var region in CountryCodes.Split(' ').Select(code => Region(language, code)))
        {
            if (region.CurrencyNativeName != region.ISOCurrencySymbol)
            {
                names.TryAdd(region.ISOCurrencySymbol, region.CurrencyNativeName);
            }
        }

        return names;
    }
}
