using System.Net;
using ErpCore.IntegrationTests.Payments;
using static ErpCore.IntegrationTests.Payments.RefundCompany;
using static ErpCore.IntegrationTests.Sales.CounterSaleCompany;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>A counter sale from a customer order with money held on it: the order's money goes first and the payment is exactly the rest.</summary>
public sealed class CounterSaleOrderTests(PostgresFixture postgres, CounterSaleHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<CounterSaleHost>
{
    private CounterSaleCompany _company = null!;

    private SalesHarness Sales => _company.Sales;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await CounterSaleCompany.OpenAsync(host, "counter-order");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task The_payment_is_the_total_less_the_orders_money()
    {
        var (order, invoice) = await OrderedAsync("30.00");

        await RefusedAsync(Sales.PostAsync(invoice), HttpStatusCode.Conflict, "sales.retail_buyer_full_payment_required");
        await AssertLeftAsync(_company.PayAndPostAsync(invoice, "100.00"), "70.00");
        await AssertHeldAsync(order, "30.00", applications: 0);
        await _company.SoldAsync(invoice, "70.00");

        await _company.AssertOwedAsync(invoice, "100.00", "0.00");
        await AssertHeldAsync(order, "0.00", applications: 1);
        Assert.Equal("70.00", Text(Assert.Single(await _company.PaymentsAsync(invoice)), "amount"));
    }

    [Fact]
    public async Task Paid_in_full_on_the_order_it_is_posted_without_a_payment()
    {
        var (order, invoice) = await OrderedAsync("100.00");

        await RefusedAsync(_company.PayAndPostAsync(invoice, "100.00"), HttpStatusCode.Conflict, "sales.retail_nothing_to_pay");
        await OkAsync(_company.PostAsync(invoice, new { }));

        await _company.AssertOwedAsync(invoice, "100.00", "0.00");
        Assert.Equal(0, await _company.CountAsync("payments.payments"));
        await AssertHeldAsync(order, "0.00", applications: 1);
    }

    [Fact]
    public async Task A_payment_that_fails_leaves_the_money_on_the_order()
    {
        var (order, invoice) = await OrderedAsync("30.00");
        host.PaymentFails = true;

        await RefusedAsync(_company.PayAndPostAsync(invoice, "70.00"), HttpStatusCode.BadRequest, "payments.exceeds_outstanding");

        await _company.AssertUntouchedAsync(invoice);
        await AssertHeldAsync(order, "30.00", applications: 0);
        Assert.Equal(0, await _company.CountAsync("payments.advance_applications"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Money_given_back_at_the_same_moment_is_not_counted_twice(bool postFirst)
    {
        var (order, invoice) = await OrderedAsync("30.00");
        Func<Task<HttpResponseMessage>> post = () => _company.PayAndPostAsync(invoice, "70.00");
        Func<Task<HttpResponseMessage>> giveBack = () => Sales.GiveBackAsync(order, "30.00");

        var answers = postFirst ? await Sales.QueuedAsync(order, post, giveBack) : await Sales.QueuedAsync(order, giveBack, post);

        if (postFirst)
        {
            Assert.Equal(HttpStatusCode.OK, answers[0].StatusCode);
            await RefusedAsync(Task.FromResult(answers[1]), HttpStatusCode.Conflict, "payments.exceeds_held");
            await _company.AssertOwedAsync(invoice, "100.00", "0.00");
        }
        else
        {
            Assert.Equal(HttpStatusCode.Created, answers[0].StatusCode);
            await AssertLeftAsync(Task.FromResult(answers[1]), "100.00");
            await _company.AssertUntouchedAsync(invoice);
        }
    }

    [Fact]
    public async Task Goods_that_are_not_the_orders_are_paid_at_the_counter()
    {
        var (order, invoice) = await OrderedAsync("100.00");
        var service = await Sales.CreateProductAsync("S-1", "service", "18");
        await EditAsync(invoice, service, "4", "25.00");

        await RefusedAsync(Sales.PostAsync(invoice), HttpStatusCode.Conflict, "sales.retail_buyer_full_payment_required");
        await _company.SoldAsync(invoice, "100.00");

        await AssertHeldAsync(order, "100.00", applications: 0);
        await _company.AssertOwedAsync(invoice, "100.00", "0.00");
    }

    [Fact]
    public async Task What_the_draft_says_is_left_is_what_posting_takes()
    {
        var (order, invoice) = await OrderedAsync("100.00");
        await EditAsync(invoice, _company.Product, "6", "30.00");
        var toPay = Text(await _company.InvoiceAsync(invoice), "toPay")!;
        Assert.Equal("80.00", toPay);

        // The draft was dearer than the payment the screen had before the edit.
        await AssertLeftAsync(_company.PayAndPostAsync(invoice, "79.99"), toPay);
        await _company.SoldAsync(invoice, toPay);

        await _company.AssertOwedAsync(invoice, "180.00", "0.00");
        await AssertHeldAsync(order, "0.00", applications: 1);
    }

    [Fact]
    public async Task The_orders_money_taken_back_is_paid_whole_by_the_payment_route()
    {
        var (order, invoice) = await OrderedAsync("30.00");
        await _company.SoldAsync(invoice, "70.00");
        var application = Id((await Sales.AdvancesAsync(order)).GetProperty("applications")[0]);
        await CreatedAsync(Sales.TakeBackAsync(application));
        await _company.AssertOwedAsync(invoice, "70.00", "30.00");

        await RefusedAsync(_company.PayAsync(invoice, "20.00"), HttpStatusCode.Conflict, "payments.retail_buyer_full_amount_required");
        await CreatedAsync(_company.PayAsync(invoice, "30.00"));

        await _company.AssertOwedAsync(invoice, "100.00", "0.00");
    }

    /// <summary>An order of the retail buyer worth 100.00 with money on it, and the draft that sells all of it.</summary>
    private async Task<(Guid Order, Guid Invoice)> OrderedAsync(string held)
    {
        var order = await Sales.AdvanceOrderAsync(_company.Buyer, _company.Shop, _company.Product, "4", "25.00");
        await Sales.TakenAsync(order, held);
        return (order, await Sales.SoldAsync(order, "4"));
    }

    private async Task EditAsync(Guid invoice, Guid product, string quantity, string unitPrice)
    {
        var version = (await _company.InvoiceAsync(invoice)).GetProperty("version").GetInt32();
        await OkAsync(Sales.PutJsonAsync($"/api/sales/invoices/{invoice}", new
        {
            customerId = _company.Buyer,
            issueDate = Sales.Today,
            warehouseId = _company.Shop,
            version,
            lines = new[] { new { productId = product, quantity, unitPrice, discountPercent = "0" } },
        }));
    }

    private async Task AssertHeldAsync(Guid order, string held, int applications)
    {
        var money = await Sales.AdvancesAsync(order);
        Assert.Equal((held, applications), (Text(money, "held"), money.GetProperty("applications").GetArrayLength()));
    }
}
