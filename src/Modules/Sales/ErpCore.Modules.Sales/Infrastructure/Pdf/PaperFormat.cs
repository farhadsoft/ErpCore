using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ErpCore.Modules.Sales.Infrastructure.Pdf;

/// <summary>
/// How a document writes numbers, money, percents and dates (ADR-0012): the company's saved display format, else the preset of the
/// document's language, the same as the web's <c>presets.ts</c>; German is the paper's own, the web has no such preset. Two choices
/// of the format are for screens only: a document always prints every stored decimal, because a rounded sum would be a wrong sum, and
/// the currency's code, because the embedded font has no sign for the manat.
/// </summary>
internal sealed partial record PaperFormat(
    string Decimal,
    string Group,
    bool CurrencyBefore,
    string MoneyGap,
    string Negative,
    string PercentGap,
    string DatePattern)
{
    private const string Nbsp = "\u00a0";
    private const string Minus = "\u2212";

    private static readonly PaperFormat Neutral = new(".", ",", true, Nbsp, "minus", string.Empty, "yyyy-MM-dd");
    private static readonly PaperFormat CommaDecimal = new(",", Nbsp, false, Nbsp, "minus", string.Empty, "dd.MM.yyyy");
    private static readonly PaperFormat German = CommaDecimal with { Group = "." };

    /// <summary>A saved format that cannot be read gives the preset: a layout choice never withholds a document.</summary>
    public static PaperFormat For(string? savedJson, string language) => Read(savedJson) ?? language switch
    {
        "az" or "uk" or "pl" => CommaDecimal,
        "de" => German,
        _ => Neutral,
    };

    /// <summary>Money without its currency, whose column head or line names it.</summary>
    public string Amount(decimal value) => Signed(value, Digits(Math.Abs(value), "0.00"));

    /// <summary>A unit price keeps up to 4 decimals, so a change below a cent does not print as no change.</summary>
    public string UnitAmount(decimal value) => Signed(value, Digits(Math.Abs(value), "0.00##"));

    public string Money(decimal value, string currency)
    {
        var digits = Digits(Math.Abs(value), "0.00");
        return Signed(value, CurrencyBefore ? currency + MoneyGap + digits : digits + MoneyGap + currency);
    }

    public string Quantity(decimal value) => (value < 0m ? Minus : string.Empty) + Digits(Math.Abs(value), "0.####");

    public string Percent(decimal value) => Quantity(value) + PercentGap + "%";

    public string Date(DateOnly value) => value.ToString(DatePattern, CultureInfo.InvariantCulture);

    private string Signed(decimal value, string text) => value >= 0m ? text : Negative switch
    {
        "parentheses" => $"({text})",
        "hyphen" => "-" + text,
        _ => Minus + text,
    };

    private string Digits(decimal value, string pattern)
    {
        var parts = value.ToString(pattern, CultureInfo.InvariantCulture).Split('.');
        var integer = Thousands().Replace(parts[0], Group);
        return parts.Length == 1 ? integer : integer + Decimal + parts[1];
    }

    private static PaperFormat? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var money = root.GetProperty("money");
            return new PaperFormat(
                Text(root.GetProperty("number"), "decimal"),
                Text(root.GetProperty("number"), "group"),
                Text(money, "position") == "before",
                Gap(money),
                Text(money, "negative"),
                Gap(root.GetProperty("percent")),
                Text(root.GetProperty("date"), "pattern"));
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string Text(JsonElement parent, string name) => parent.GetProperty(name).GetString() ?? throw new JsonException();

    private static string Gap(JsonElement parent) => Text(parent, "gap") == "space" ? Nbsp : string.Empty;

    [GeneratedRegex(@"\B(?=(\d{3})+(?!\d))", RegexOptions.CultureInvariant)]
    private static partial Regex Thousands();
}
