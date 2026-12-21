using ErpCore.Modules.Identity.Infrastructure;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>The shared comparison behind "nobody grants what they lack" and "nobody changes a member above them" (GH #690).</summary>
public sealed class MemberAccessTests
{
    [Fact]
    public void A_caller_holding_everything_dominates_every_target()
    {
        Assert.True(MemberAccess.Dominates(["*"], ["*"]));
        Assert.True(MemberAccess.Dominates(["*"], ["sales.write", "identity.members.manage"]));
    }

    [Fact]
    public void A_caller_without_star_does_not_dominate_an_administrator()
    {
        Assert.False(MemberAccess.Dominates(["identity.members.read", "identity.members.manage"], ["*"]));
    }

    [Fact]
    public void A_target_with_one_permission_the_caller_lacks_is_not_dominated()
    {
        Assert.False(MemberAccess.Dominates(["identity.members.manage"], ["identity.members.manage", "sales.write"]));
    }

    [Fact]
    public void A_target_within_the_callers_access_is_dominated_and_so_is_a_member_without_roles()
    {
        Assert.True(MemberAccess.Dominates(["identity.members.manage", "sales.write"], ["sales.write"]));
        Assert.True(MemberAccess.Dominates(["identity.members.manage"], []));
    }

    [Theory]
    [InlineData("", "", true)]
    [InlineData("a,b", "a,b", true)]
    [InlineData("a,b", "a", true)]
    [InlineData("a", "a,b", false)]
    [InlineData("*", "a,b", true)]
    [InlineData("a,b", "*", false)]
    [InlineData("*", "*", true)]
    public void Dominates_truth_table(string caller, string target, bool expected) =>
        Assert.Equal(expected, MemberAccess.Dominates(Set(caller), Set(target)));

    private static string[] Set(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Ungranted_names_what_the_caller_lacks_in_order()
    {
        Assert.Equal(["sales.write", "stock.write"], MemberAccess.Ungranted(["stock.write", "sales.read", "sales.write"], ["sales.read"]));
        Assert.Empty(MemberAccess.Ungranted(["*"], ["*"]));
    }
}
