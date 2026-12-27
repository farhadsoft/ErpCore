using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// The home page adds the debts up by a read of its own (ERPCO-726). Every test that reads the receivables report of a date asks here
/// whether the home page of that date says the same, so each case those tests make is a case of the short read too.
/// </summary>
internal static class HomeDebts
{
    private static readonly string[] PastDue = ["days1To30", "days31To60", "days61To90", "over90"];

    public static async Task AssertAgreeAsync(HttpClient client, string asOf, JsonElement report)
    {
        var totals = report.GetProperty("totals");
        var overdue = PastDue.Sum(column => SalesHarness.Amount(totals.GetProperty(column)));
        var home = (await client.GetFromJsonAsync<JsonElement>(
            $"/api/reporting/dashboard?asOf={asOf}", TestContext.Current.CancellationToken)).GetProperty("receivables");
        Assert.Equal(
            (asOf, SalesHarness.Amount(totals.GetProperty("current")) + overdue, overdue),
            (asOf, SalesHarness.Amount(home.GetProperty("open")), SalesHarness.Amount(home.GetProperty("overdue"))));
    }
}
