using System.Globalization;
using ErpCore.Modules.Sales.Application;

namespace ErpCore.Modules.Sales.Tests;

public sealed class AmountTextTests
{
    [Theory]
    [InlineData("21", "21")]
    [InlineData(" 21 ", "21")]
    [InlineData("21,5", "21.5")]
    [InlineData("21.50", "21.5")]
    [InlineData("1250,40", "1250.4")]
    [InlineData("1 250,40", "1250.4")]
    [InlineData("1\u00a0250,40", "1250.4")]
    [InlineData("1.250,40", "1250.4")]
    [InlineData("1,250.40", "1250.4")]
    [InlineData("1.250", "1250")]
    [InlineData("1.250.000", "1250000")]
    public void An_amount_is_read_as_any_country_writes_it(string typed, string amount) =>
        Assert.Equal(decimal.Parse(amount, CultureInfo.InvariantCulture), AmountText.Read(typed));

    [Theory]
    [InlineData("")]
    [InlineData("gips")]
    [InlineData("sement 50")]
    [InlineData("SF/2026/0021")]
    [InlineData("21 50")]
    [InlineData("1.250.40")]
    [InlineData("1,2500")]
    [InlineData("-21")]
    [InlineData("21,")]
    [InlineData("1234567890123456")]
    public void Any_other_text_is_no_amount(string typed) => Assert.Null(AmountText.Read(typed));
}
