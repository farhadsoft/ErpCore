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

    [Fact]
    public void Text_that_cannot_be_composed_is_searched_as_it_came() =>
        Assert.Equal("%a\uD800%", LikePattern.ContainsSearch("A\uD800"));
}
