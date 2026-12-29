using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// The end of a day for a cashier limited to one shop (decision 183): that shop's money, till and unpaid sales, and nothing of another
/// shop's, whatever the address names.
/// </summary>
public sealed class CashierDayTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private RefundCompany _company = null!;

    /// <summary>The day <see cref="RefundCompany.InvoiceAsync"/> sells on.</summary>
    private static DateOnly SaleDay => Today.AddDays(-10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync(host, "cashierday");
    }

    public async ValueTask DisposeAsync()
    {
        host.Reads.Change = null;
        await _company.DisposeAsync();
    }

    [Fact]
    public async Task A_cashier_reads_the_own_shops_day_till_and_unpaid_sales_and_nothing_of_another_shop()
    {
        var other = await SecondShopAsync();
        var paid = await _company.InvoiceAsync();
        var owing = await _company.InvoiceAsync();
        var theirs = await _company.InvoiceAsync(other);
        var own = await _company.PaidAsync(paid, "100.00", Today, "cash", _company.Shop);
        var partly = await _company.PaidAsync(owing, "40.00", Today, "cash", _company.Shop);
        await _company.PaidAsync(theirs, "55.00", Today, "cash", other);
        var cashier = await CashierAsync();

        var day = await ReadAsync(cashier, $"/api/payments/day-totals?warehouseId={_company.Shop}");
        Assert.Equal(
            new[] { own, partly }.Order(),
            day.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()).Order());

        var till = await ReadAsync(cashier, $"/api/payments/day-totals/till?warehouseId={_company.Shop}");
        Assert.Equal("140.00", till.GetProperty("sales").GetString());
        Assert.Equal("140.00", till.GetProperty("now").GetString());

        var unpaid = await ReadAsync(cashier, $"/api/payments/day-totals/unpaid?warehouseId={_company.Shop}&date={Text(SaleDay)}");
        var row = Assert.Single(unpaid.GetProperty("invoices").EnumerateArray());
        Assert.Equal(owing.Id, row.GetProperty("invoiceId").GetGuid());
        Assert.Equal("100.00", row.GetProperty("amount").GetString());
        Assert.Equal("60.00", row.GetProperty("outstanding").GetString());
        Assert.Equal("60.00", Assert.Single(unpaid.GetProperty("totals").EnumerateArray()).GetProperty("amount").GetString());

        var balances = await ReadAsync(cashier, $"/api/payments/receivables?invoiceId={owing.Id}&invoiceId={theirs.Id}");
        var balance = Assert.Single(balances.EnumerateArray());
        Assert.Equal(owing.Id, balance.GetProperty("invoiceId").GetGuid());
        Assert.Equal("40.00", balance.GetProperty("paid").GetString());
        Assert.Equal("60.00", balance.GetProperty("outstanding").GetString());

        string[] refused =
        [
            "/api/payments/day-totals",
            $"/api/payments/day-totals?warehouseId={other}",
            $"/api/payments/day-totals/till?warehouseId={other}",
            $"/api/payments/day-totals/unpaid?warehouseId={other}&date={Text(SaleDay)}",
        ];
        foreach (var path in refused)
        {
            var response = await cashier.GetAsync(path, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{path} answered {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task The_till_of_a_day_needs_the_right_to_money_paid_out_from_a_member_who_is_not_limited()
    {
        var (seller, _) = await _company.MemberAsync("seller", "Sales");

        var path = $"/api/payments/day-totals/till?warehouseId={_company.Shop}";
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.GetAsync(path, Ct)).StatusCode);
        await _company.ReadAsync(path);
    }

    [Fact]
    public async Task More_than_a_hundred_invoices_in_one_balance_request_are_refused()
    {
        var ids = string.Join('&', Enumerable.Range(0, 101).Select(_ => $"invoiceId={Guid.NewGuid()}"));

        var response = await _company.Sales.Client.GetAsync($"/api/payments/receivables?{ids}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<HttpClient> CashierAsync()
    {
        var (browser, _) = await _company.MemberAsync("cashier", "Sales");
        var user = await ReadAsync(browser, "/bff/user");
        await LocationScopeSetup.RestrictAsync(_company.Sales.Handler, user.GetProperty("email").GetString()!, _company.Shop);
        return browser;
    }

    private async Task<Guid> SecondShopAsync()
    {
        var second = await _company.Sales.CreateWarehouseAsync("SECOND");
        await _company.Sales.TrackedAsync(() => _company.Sales.ReceiveAsync(second, _company.Product, 100m, 10.00m));
        return second;
    }

    private static async Task<JsonElement> ReadAsync(HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
