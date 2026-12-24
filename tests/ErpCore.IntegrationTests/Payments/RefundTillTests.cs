using System.Net;
using System.Text.Json;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// The till: the shop whose drawer took or gave the money, which need not be the shop that sold. Every rule is asked of a payment and
/// of a refund, because each is stored on its own row.
/// </summary>
public sealed class RefundTillTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private RefundCompany _company = null!;

    public async ValueTask InitializeAsync()
    {
        host.Reads.Change = null;
        await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync(host, "till");
    }

    public async ValueTask DisposeAsync()
    {
        host.Reads.Change = null;
        await _company.DisposeAsync();
    }

    [Theory]
    [InlineData("cash")]
    [InlineData("card")]
    public async Task Without_a_named_till_the_money_is_the_invoices_shops(string method)
    {
        await _company.Sales.CreateWarehouseAsync("SECOND");

        Assert.Equal(_company.Shop, Till(await CreatedAsync(PayAsync(await _company.InvoiceAsync(), method))));
        Assert.Equal(_company.Shop, Till(await CreatedAsync(GiveBackAsync(await _company.OwedInvoiceAsync(), method))));
    }

    [Theory]
    [InlineData("cash")]
    [InlineData("card")]
    public async Task A_named_till_is_kept_though_another_shop_sold(string method)
    {
        var second = await _company.Sales.CreateWarehouseAsync("SECOND");
        var invoice = await _company.InvoiceAsync();
        var owed = await _company.OwedInvoiceAsync();

        Assert.Equal(second, Till(await CreatedAsync(PayAsync(invoice, method, second))));
        Assert.Equal(second, Till(await CreatedAsync(GiveBackAsync(owed, method, second))));

        // The stored row says the same as the answer.
        Assert.Equal(second, Till(Assert.Single(await _company.RowsAsync($"?invoiceId={invoice.Id}"))));
        Assert.Equal(second, Till((await _company.RowsAsync($"?invoiceId={owed.Id}"))[0]));
    }

    [Fact]
    public async Task The_bank_has_no_till_so_it_keeps_the_invoices_shop_and_refuses_a_named_one()
    {
        var second = await _company.Sales.CreateWarehouseAsync("SECOND");
        var invoice = await _company.InvoiceAsync();
        var owed = await _company.OwedInvoiceAsync();

        await RefusedAsync(PayAsync(invoice, "bank", second), HttpStatusCode.BadRequest, "payments.till_invalid");
        await RefusedAsync(GiveBackAsync(owed, "bank", second), HttpStatusCode.BadRequest, "payments.till_invalid");
        Assert.Empty(await _company.RowsAsync($"?invoiceId={invoice.Id}"));
        Assert.Equal(0, await _company.RefundCountAsync(owed));

        Assert.Equal(_company.Shop, Till(await CreatedAsync(PayAsync(invoice, "bank"))));
        Assert.Equal(_company.Shop, Till(await CreatedAsync(GiveBackAsync(owed, "bank"))));
    }

    [Fact]
    public async Task A_deactivated_an_unknown_and_another_companys_warehouse_are_no_till()
    {
        var closed = await _company.Sales.CreateWarehouseAsync("CLOSED");
        await _company.DeactivateAsync(closed, "CLOSED");
        await using var stranger = await OpenAsync(host, "till-stranger");
        var invoice = await _company.InvoiceAsync();
        var owed = await _company.OwedInvoiceAsync();

        foreach (var till in new[] { closed, Guid.CreateVersion7(), stranger.Shop, Guid.Empty })
        {
            await RefusedAsync(PayAsync(invoice, "cash", till), HttpStatusCode.BadRequest, "payments.till_invalid");
            await RefusedAsync(GiveBackAsync(owed, "cash", till), HttpStatusCode.BadRequest, "payments.till_invalid");
        }

        Assert.Empty(await _company.RowsAsync($"?invoiceId={invoice.Id}"));
        Assert.Equal(0, await _company.RefundCountAsync(owed));
    }

    [Fact]
    public async Task When_the_invoices_shop_is_closed_the_only_open_one_is_taken_and_of_several_one_must_be_named()
    {
        var second = await _company.Sales.CreateWarehouseAsync("SECOND");
        var third = await _company.Sales.CreateWarehouseAsync("THIRD");
        await AssertTillsAsync(await _company.InvoiceAsync(), await _company.OwedInvoiceAsync(), second, third);
    }

    [Fact]
    public async Task When_the_invoice_names_no_shop_the_only_open_one_is_taken_and_of_several_one_must_be_named()
    {
        var second = await _company.Sales.CreateWarehouseAsync("SECOND");
        var third = await _company.Sales.CreateWarehouseAsync("THIRD");
        var invoice = await _company.InvoiceWithoutShopAsync();

        // Such an invoice cannot be credited, so for the refund only the read says that the shop is missing.
        var owed = await _company.OwedInvoiceAsync();
        host.Reads.Change = (info, _) => info.InvoiceId == owed.Id ? info with { WarehouseId = null } : info;

        // By bank it is stored as none, never as an empty id.
        Assert.Null(Till(await CreatedAsync(PayAsync(invoice, "bank"))));
        await AssertTillsAsync(invoice, owed, second, third);
    }

    /// <summary>The company's own shop is closed first, then the other two, one by one.</summary>
    private async Task AssertTillsAsync(PostedInvoice invoice, PostedInvoice owed, Guid second, Guid third)
    {
        await _company.DeactivateAsync(_company.Shop, "MAIN");
        await RefusedAsync(PayAsync(invoice, "cash"), HttpStatusCode.BadRequest, "payments.till_required");
        await RefusedAsync(GiveBackAsync(owed, "cash"), HttpStatusCode.BadRequest, "payments.till_required");

        await _company.DeactivateAsync(second, "SECOND");
        Assert.Equal(third, Till(await CreatedAsync(PayAsync(invoice, "cash"))));
        Assert.Equal(third, Till(await CreatedAsync(GiveBackAsync(owed, "cash"))));

        await _company.DeactivateAsync(third, "THIRD");
        Assert.Null(Till(await CreatedAsync(PayAsync(invoice, "cash"))));
        Assert.Null(Till(await CreatedAsync(GiveBackAsync(owed, "cash"))));
    }

    private Task<HttpResponseMessage> PayAsync(PostedInvoice invoice, string method, Guid? till = null) =>
        _company.PayAsync(invoice, "10.00", method, Today, till);

    private Task<HttpResponseMessage> GiveBackAsync(PostedInvoice invoice, string method, Guid? till = null) =>
        _company.RefundAsync(invoice, "10.00", method, method == "cash" ? null : Today, till);

    private static Guid? Till(JsonElement row)
    {
        var till = row.GetProperty("warehouseId");
        return till.ValueKind == JsonValueKind.Null ? null : till.GetGuid();
    }
}
