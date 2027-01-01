using ErpCore.Infrastructure.Records;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>The typed half of the search folding (decision 179); the database's half is proven by the integration tests.</summary>
public sealed class SearchFoldingTests
{
    [Theory]
    [InlineData("Şəfəq", "%sefeq%")]
    [InlineData("MUĞAN", "%mugan%")]
    [InlineData("ıİIƏəŞşÇçÖöÜüĞğ", "%iiieessccoouugg%")]
    // A letter and a separate accent compose to one letter first.
    [InlineData("S\u0327o\u0308g\u0306u\u0308l", "%sogul%")]
    [InlineData("Łódź", "%łódź%")]
    [InlineData(@"50%_\", @"%50\%\_\\%")]
    public void The_typed_text_is_folded_as_the_stored_column_is(string typed, string pattern) =>
        Assert.Equal(pattern, LikePattern.ContainsSearch(typed));

    [Theory]
    [InlineData("Sement 50", new[] { "%sement%", "%50%" })]
    [InlineData("  boya \t 10  boya ", new[] { "%boya%", "%10%" })]
    [InlineData("AĞ Boya", new[] { "%ag%", "%boya%" })]
    [InlineData("50% _", new[] { @"%50\%%", @"%\_%" })]
    // With no word in it, the text is searched as it came: a blank one does not match everything.
    [InlineData(" ", new[] { "% %" })]
    public void Each_typed_word_is_searched_on_its_own(string typed, string[] patterns) =>
        Assert.Equal(patterns, LikePattern.ContainsWords(typed));

    [Theory]
    [InlineData("Sement M400 50 kq", "sement 50", true)]
    [InlineData("Boya ağ 10 l", "10 BOYA", true)]
    [InlineData("PPR boru 20 mm", "boru ppr", true)]
    [InlineData("Boya ağ 10 l", "boya 20", false)]
    public void A_text_has_the_words_in_any_order(string text, string typed, bool found) =>
        Assert.Equal(found, LikePattern.HasWords(text, LikePattern.SearchWords(typed)));

    [Fact]
    public void Text_that_cannot_be_composed_is_searched_as_it_came() =>
        Assert.Equal("%a\uD800%", LikePattern.ContainsSearch("A\uD800"));
}
