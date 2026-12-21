using System.Text;
using ErpCore.Modules.Identity.Infrastructure;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// The display format's closed choices: the az and en presets of the web's <c>presets.ts</c> pass and are stored in one
/// canonical form; anything outside the choices, an unknown or missing property, or a body over 1 KB is
/// <c>identity.display_format_invalid</c>.
/// </summary>
public sealed class DisplayFormatValidationTests
{
    private const string Az =
        """{"version":1,"number":{"decimal":",","group":"\u00a0"},"money":{"decimals":"auto","currency":"symbol","position":"after","gap":"space","negative":"minus"},"percent":{"gap":"none"},"date":{"pattern":"dd.MM.yyyy","hours":24}}""";

    private const string En =
        """{"version":1,"number":{"decimal":".","group":","},"money":{"decimals":"auto","currency":"code","position":"before","gap":"space","negative":"minus"},"percent":{"gap":"none"},"date":{"pattern":"yyyy-MM-dd","hours":24}}""";

    [Theory]
    [InlineData(Az)]
    [InlineData(En)]
    public void A_preset_passes_and_is_stored_as_sent(string format)
    {
        var parsed = DisplayFormatService.Parse(Body($$"""{"format":{{format}}}"""));

        Assert.True(parsed.IsSuccess, parsed.Error?.Message);
        Assert.Equal(Unescape(format), Unescape(parsed.Value!));
    }

    [Fact]
    public void Null_clears_the_format()
    {
        var parsed = DisplayFormatService.Parse(Body("""{"format":null}"""));

        Assert.True(parsed.IsSuccess);
        Assert.Null(parsed.Value);
    }

    [Fact]
    public void The_stored_text_is_canonical_whatever_the_order_and_spacing_sent()
    {
        const string shuffled = """
            { "format": { "date": { "hours": 12, "pattern": "M/d/yy" }, "percent": { "gap": "space" },
              "money": { "negative": "parentheses", "gap": "none", "position": "before", "currency": "code", "decimals": 4 },
              "number": { "group": "'", "decimal": "." }, "version": 1 } }
            """;

        var parsed = DisplayFormatService.Parse(Body(shuffled));

        Assert.True(parsed.IsSuccess, parsed.Error?.Message);
        Assert.Equal(
            """{"version":1,"number":{"decimal":".","group":"'"},"money":{"decimals":4,"currency":"code","position":"before","gap":"none","negative":"parentheses"},"percent":{"gap":"space"},"date":{"pattern":"M/d/yy","hours":12}}""",
            Unescape(parsed.Value!));
    }

    public static TheoryData<string, string> Invalid => new()
    {
        { "decimal equals group", Replace("\"group\":\"\\u00a0\"", "\"group\":\",\"") },
        { "decimals 5", Replace("\"decimals\":\"auto\"", "\"decimals\":5") },
        { "decimals -1", Replace("\"decimals\":\"auto\"", "\"decimals\":-1") },
        { "decimals 2.0", Replace("\"decimals\":\"auto\"", "\"decimals\":2.0") },
        { "decimals as text", Replace("\"decimals\":\"auto\"", "\"decimals\":\"2\"") },
        { "unknown currency choice", Replace("\"currency\":\"symbol\"", "\"currency\":\"name\"") },
        { "unknown negative choice", Replace("\"negative\":\"minus\"", "\"negative\":\"red\"") },
        { "unknown position", Replace("\"position\":\"after\"", "\"position\":\"middle\"") },
        { "unknown money gap", Replace("\"gap\":\"space\"", "\"gap\":\"tab\"") },
        { "unknown percent gap", Replace("\"percent\":{\"gap\":\"none\"}", "\"percent\":{\"gap\":\"wide\"}") },
        { "a word where a separator belongs", Replace("\"decimal\":\",\"", "\"decimal\":\"comma\"") },
        { "a plain space group", Replace("\"group\":\"\\u00a0\"", "\"group\":\" \"") },
        { "an underscore group", Replace("\"group\":\"\\u00a0\"", "\"group\":\"_\"") },
        { "an extra property in the format", Replace("\"version\":1,", "\"version\":1,\"label\":\"faiz\",") },
        { "an extra property in money", Replace("\"decimals\":\"auto\",", "\"decimals\":\"auto\",\"sign\":\"%\",") },
        { "a missing property", Replace(",\"percent\":{\"gap\":\"none\"}", string.Empty) },
        { "a repeated property", Replace("\"version\":1,", "\"version\":1,\"version\":1,") },
        { "version 2", Replace("\"version\":1", "\"version\":2") },
        { "letters in the date pattern", Replace("dd.MM.yyyy", "dd.MMM.yyyy") },
        { "a word in the date pattern", Replace("dd.MM.yyyy", "dd.MM.yyyy 'il'") },
        { "a field twice in the date pattern", Replace("dd.MM.yyyy", "dd.dd.yyyy") },
        { "two separators in the date pattern", Replace("dd.MM.yyyy", "dd.MM/yyyy") },
        { "a three-digit year", Replace("dd.MM.yyyy", "dd.MM.yyy") },
        { "a newline after the date pattern", Replace("dd.MM.yyyy", "dd.MM.yyyy\\n") },
        { "hours 13", Replace("\"hours\":24", "\"hours\":13") },
        { "hours as text", Replace("\"hours\":24", "\"hours\":\"24\"") },
        { "an extra property beside format", $$"""{"format":{{Az}},"companyId":"00000000-0000-0000-0000-000000000001"}""" },
        { "no format property", "{}" },
        { "format as text", """{"format":"az"}""" },
        { "an array body", "[]" },
        { "trailing bytes", $$"""{"format":null} {}""" },
        { "not JSON", "format=az" },
        { "over 1 KB", $$"""{"format":null}{{new string(' ', 1024)}}""" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void A_document_outside_the_closed_choices_is_refused(string because, string body)
    {
        var parsed = DisplayFormatService.Parse(Body(body));

        Assert.True(parsed.IsFailure, because);
        Assert.Equal("identity.display_format_invalid", parsed.Error!.Code);
    }

    private static string Replace(string from, string to)
    {
        Assert.Contains(from, Az, StringComparison.Ordinal);
        return $$"""{"format":{{Az.Replace(from, to, StringComparison.Ordinal)}}}""";
    }

    private static byte[] Body(string json) => Encoding.UTF8.GetBytes(json);

    /// <summary>The writer escapes a no-break space and an apostrophe; compare the characters, not the escapes.</summary>
    private static string Unescape(string json) => System.Text.RegularExpressions.Regex.Unescape(json);
}
