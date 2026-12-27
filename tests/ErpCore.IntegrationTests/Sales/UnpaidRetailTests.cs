using System.Net;
using ErpCore.IntegrationTests.Payments;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;
using static ErpCore.IntegrationTests.Payments.RefundCompany;
using static ErpCore.IntegrationTests.Sales.CounterSaleCompany;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>The list of unpaid retail sales (ERPCO-725): what a shop's retail buyer owes after money was taken back.</summary>
public sealed class UnpaidRetailTests(PostgresFixture postgres, CounterSaleHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<CounterSaleHost>
{
    private const string Path = "/api/payments/unpaid-retail";

    private CounterSaleCompany _company = null!;

    private SalesHarness Sales => _company.Sales;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await CounterSaleCompany.OpenAsync(host, "unpaid-retail");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_sale_is_listed_only_while_its_money_is_taken_back()
    {
        var first = await SoldAsync(_company);
        var second = await SoldAsync(_company);
        await AssertListedAsync("0.00");

        await UndoneAsync(_company, second);
        await UndoneAsync(_company, first);

        await AssertListedAsync("200.00", (first, "100.00"), (second, "100.00"));
        var listed = (await _company.ReadAsync(Path)).GetProperty("invoices")[0];
        Assert.Equal(Text(await _company.InvoiceAsync(first), "number"), Text(listed, "number"));

        await CreatedAsync(_company.PayAsync(first, "100.00"));

        await AssertListedAsync("100.00", (second, "100.00"));
    }

    [Fact]
    public async Task Only_retail_buyers_of_the_asked_shop_are_listed()
    {
        var named = await _company.DraftAsync(customer: _company.Customer);
        await OkAsync(_company.PostAsync(named, new { }));
        var payment = Id(await CreatedAsync(_company.PayAsync(named, "100.00")));
        await CreatedAsync(_company.UndoAsync(payment));
        var retail = await SoldAsync(_company);
        await UndoneAsync(_company, retail);

        await AssertListedAsync("100.00", (retail, "100.00"));
        await AssertListedAsync($"?warehouseId={_company.Shop}", "100.00", (retail, "100.00"));
        await AssertListedAsync($"?warehouseId={await WarehouseAsync(Sales.Client)}", "0.00");
    }

    [Fact]
    public async Task A_credit_note_lowers_what_is_listed()
    {
        var invoice = await SoldAsync(_company);
        await UndoneAsync(_company, invoice);
        var line = Id((await _company.InvoiceAsync(invoice)).GetProperty("lines")[0]);

        await CreditedAsync(invoice, line, "1");
        await AssertListedAsync("75.00", (invoice, "75.00"));

        await CreditedAsync(invoice, line, "3");
        await AssertListedAsync("0.00");
    }

    [Fact]
    public async Task The_orders_money_taken_back_is_listed()
    {
        var order = await Sales.AdvanceOrderAsync(_company.Buyer, _company.Shop, _company.Product, "4", "25.00");
        await Sales.TakenAsync(order, "30.00");
        var invoice = await Sales.SoldAsync(order, "4");
        await _company.SoldAsync(invoice, "70.00");
        await AssertListedAsync("0.00");

        await CreatedAsync(Sales.TakeBackAsync(Id((await Sales.AdvancesAsync(order)).GetProperty("applications")[0])));

        await AssertListedAsync("30.00", (invoice, "30.00"));
    }

    [Fact]
    public async Task It_is_for_members_who_read_payments_in_their_own_company_and_are_not_limited_to_a_shop()
    {
        var invoice = await SoldAsync(_company);
        await UndoneAsync(_company, invoice);
        await using var other = await CounterSaleCompany.OpenAsync(host, "unpaid-retail-other");
        var theirs = await SoldAsync(other);
        await UndoneAsync(other, theirs);

        await AssertListedAsync("100.00", (invoice, "100.00"));
        await AssertListedAsync($"?warehouseId={other.Shop}", "0.00");

        var storekeeper = await MemberAsync(host.Harness, Sales.Client, "Warehouse");
        Assert.Equal(HttpStatusCode.Forbidden, (await storekeeper.Browser.GetAsync(Path, Ct)).StatusCode);

        var seller = await MemberAsync(host.Harness, Sales.Client, "Sales");
        await RestrictAsync(host.Harness, seller.Email, _company.Shop);
        await RefusedAsync(seller.Browser.GetAsync(Path, Ct), HttpStatusCode.Forbidden, "access.out_of_scope");
    }

    private static async Task<Guid> SoldAsync(CounterSaleCompany company)
    {
        var invoice = await company.DraftAsync();
        await company.SoldAsync(invoice, "100.00");
        return invoice;
    }

    private static async Task UndoneAsync(CounterSaleCompany company, Guid invoice) =>
        await CreatedAsync(company.UndoAsync(Id(Assert.Single(await company.PaymentsAsync(invoice)))));

    private async Task CreditedAsync(Guid invoice, Guid line, string quantity)
    {
        var note = Id(await CreatedAsync(Sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = Sales.Today, lines = new[] { new { invoiceLineId = line, quantity } } })));
        await OkAsync(_company.PostAsync(note, new { }));
    }

    private Task AssertListedAsync(string total, params (Guid Invoice, string Outstanding)[] invoices) =>
        AssertListedAsync(string.Empty, total, invoices);

    private async Task AssertListedAsync(string query, string total, params (Guid Invoice, string Outstanding)[] invoices)
    {
        var read = await _company.ReadAsync(Path + query);

        Assert.Equal(("AZN", total), (Text(read, "currency"), Text(read, "total")));
        Assert.Equal(
            invoices.Select(expected => (expected.Invoice, (string?)expected.Outstanding)),
            read.GetProperty("invoices").EnumerateArray().Select(row => (row.GetProperty("invoiceId").GetGuid(), Text(row, "outstanding"))));
    }
}
