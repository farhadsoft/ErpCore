using ErpCore.Modules.Ledger.Application;

namespace ErpCore.Modules.Ledger.Tests;

public sealed class ChartTests
{
    [Fact]
    public void A_role_of_an_account_that_is_not_active_is_refused_with_the_code_of_the_account()
    {
        var chart = new Chart(new Dictionary<string, string> { ["cash"] = "221" }, new HashSet<string> { "211" });

        var refused = chart.Resolve("cash").Error;

        Assert.Equal("ledger.account_unknown", refused?.Code);
        Assert.Equal("221", refused?.Extensions?["account"]);
    }
}
