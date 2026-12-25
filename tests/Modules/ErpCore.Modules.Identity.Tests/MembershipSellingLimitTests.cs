using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Tests;

public sealed class MembershipSellingLimitTests
{
    [Theory]
    [InlineData("0", true)]
    [InlineData("12.50", true)]
    [InlineData("12.500", true)]
    [InlineData("100", true)]
    [InlineData("100.01", false)]
    [InlineData("-0.01", false)]
    [InlineData("12.505", false)]
    public void A_discount_limit_is_0_to_100_with_two_decimals(string text, bool valid)
    {
        var percent = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(valid, MembershipSellingLimit.IsValidPercent(percent));
    }

    [Fact]
    public void An_invalid_change_throws_and_keeps_the_old_limit()
    {
        var list = Guid.NewGuid();
        var limit = new MembershipSellingLimit(new TenantId(Guid.NewGuid()), new TenantMembershipId(Guid.NewGuid()), list, 10m);

        Assert.Throws<ArgumentOutOfRangeException>(() => limit.Change(null, 100.01m));

        Assert.Equal((list, 10m), (limit.PriceListId, limit.MaxDiscountPercent));
    }
}
