using ErpCore.Modules.Sales.Domain;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>Which characters the comment of an order or invoice may hold (ERPCO-1008).</summary>
public sealed class DocumentCommentRuleTests
{
    [Theory]
    [InlineData("a\u0000b")]
    [InlineData("a\u0001b")]
    [InlineData("a\u000Bb")]
    [InlineData("a\u007Fb")]
    [InlineData("\u0000")]
    public void A_control_character_is_found(string comment) => Assert.True(DocumentComment.HasControlCharacters(comment));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Şərh: ring the gate")]
    [InlineData("first\r\nsecond\nthird\tcolumn")]
    public void The_line_breaks_and_tabs_of_a_comment_box_are_not(string? comment) =>
        Assert.False(DocumentComment.HasControlCharacters(comment));
}
