using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>A member limited to some warehouses writes on today's date only; the office chooses (decisions 94 and 149).</summary>
public sealed partial class LocationScopeTests
{
    private const string SaleDateNotToday = "sales.date_not_today";
    private const string MoneyDateNotToday = "payments.date_not_today";

    [Fact]
    public async Task A_limited_member_writes_sales_and_returns_on_todays_date_only()
    {
        var shop = await ShopOfTodayAsync("date-sales");
        var (company, member, today, yesterday) = (shop.Company, shop.Member, shop.Today, shop.Yesterday);
        var lines = new[] { Line(shop.Product) };
        object Invoice(string issued, string? sold = null, int? version = null) =>
            new { customerId = shop.Customer, warehouseId = shop.Warehouse, issueDate = issued, saleDate = sold, version, lines };

        // A new invoice, and its change.
        await AssertProblemAsync(HttpStatusCode.Conflict, SaleDateNotToday, await BffHarness.PostJsonAsync(member, "/api/sales/invoices", Invoice(yesterday)));
        await AssertProblemAsync(HttpStatusCode.Conflict, SaleDateNotToday, await BffHarness.PostJsonAsync(member, "/api/sales/invoices", Invoice(today, yesterday)));
        Assert.Empty(await IdsAsync(company.Client, "/api/sales/invoices"));
        var own = await CreatedAsync(member, "/api/sales/invoices", Invoice(today));
        var version = (await ReadAsync(member, $"/api/sales/invoices/{own}")).GetProperty("version").GetInt32();
        await AssertProblemAsync(
            HttpStatusCode.Conflict, SaleDateNotToday, await BffHarness.PutJsonAsync(member, $"/api/sales/invoices/{own}", Invoice(yesterday, version: version)));
        Assert.Equal(today, (await ReadAsync(member, $"/api/sales/invoices/{own}")).GetProperty("issueDate").GetString());

        // A draft of an earlier day, whoever made it, is not posted until it is dated today.
        var stale = await company.DraftAsync(shop.Customer, shop.Warehouse, shop.Product, 1m, 20m, yesterday);
        var staleSale = await company.DraftAsync(shop.Customer, shop.Warehouse, shop.Product, 1m, 20m, today, saleDate: yesterday);
        foreach (var draft in new[] { stale, staleSale })
        {
            await AssertProblemAsync(HttpStatusCode.Conflict, SaleDateNotToday, await BffHarness.PostJsonAsync(member, $"/api/sales/invoices/{draft}/post", new { }));
            Assert.Equal("draft", (await ReadAsync(company.Client, $"/api/sales/invoices/{draft}")).GetProperty("status").GetString());
        }

        // The office posts yesterday's draft as before; the earlier day takes its number first.
        await company.PostAndReadAsync(stale);

        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PostJsonAsync(member, $"/api/sales/invoices/{own}/post", new { })).StatusCode);

        // From an order.
        var order = await CreatedAsync(company.Client, "/api/sales/orders", new { customerId = shop.Customer, orderDate = yesterday, warehouseId = shop.Warehouse, lines });
        await AssertProblemAsync(
            HttpStatusCode.Conflict, SaleDateNotToday, await BffHarness.PostJsonAsync(member, $"/api/sales/orders/{order}/invoice", new { issueDate = yesterday }));
        Assert.Equal(
            HttpStatusCode.Created, (await BffHarness.PostJsonAsync(member, $"/api/sales/orders/{order}/invoice", new { issueDate = today })).StatusCode);

        // A return: refused on an earlier day, today where no date is named.
        var line = (await ReadAsync(company.Client, $"/api/sales/invoices/{stale}")).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var credit = new[] { new { invoiceLineId = line, quantity = "0.25" } };
        var path = $"/api/sales/invoices/{stale}/credit-notes";
        await AssertProblemAsync(HttpStatusCode.Conflict, SaleDateNotToday, await BffHarness.PostJsonAsync(member, path, new { issueDate = yesterday, lines = credit }));
        var note = await CreatedAsync(member, path, new { lines = credit });
        Assert.Equal(today, (await ReadAsync(member, $"/api/sales/invoices/{note}")).GetProperty("issueDate").GetString());

        var oldNote = await CreatedAsync(company.Client, path, new { issueDate = yesterday, lines = credit });
        await AssertProblemAsync(HttpStatusCode.Conflict, SaleDateNotToday, await BffHarness.PostJsonAsync(member, $"/api/sales/invoices/{oldNote}/post", new { }));
        Assert.Equal("draft", (await ReadAsync(company.Client, $"/api/sales/invoices/{oldNote}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_limited_member_takes_and_gives_money_on_todays_date_only()
    {
        var shop = await ShopOfTodayAsync("date-money");
        var (company, member, today, yesterday) = (shop.Company, shop.Member, shop.Today, shop.Yesterday);
        await company.MapExpensesAsync();
        var invoice = await company.DraftAsync(shop.Customer, shop.Warehouse, shop.Product, 4m, 20m, yesterday);
        var posted = await company.PostAndReadAsync(invoice);
        object Payment(string? date) => new { invoiceId = invoice, amount = "5.00", method = "cash", paymentDate = date, warehouseId = shop.Warehouse };

        // A payment. The screen sends the date it shows; a call that leaves it out gets today's.
        await AssertProblemAsync(HttpStatusCode.Conflict, MoneyDateNotToday, await BffHarness.PostJsonAsync(member, "/api/payments/payments", Payment(yesterday)));
        Assert.Empty(await IdsAsync(company.Client, "/api/payments/payments"));
        var asShown = await ReadCreatedAsync(member, "/api/payments/payments", Payment(today));
        Assert.Equal(today, asShown.GetProperty("paymentDate").GetString());
        var unsaid = await ReadCreatedAsync(
            member, "/api/payments/payments", new { invoiceId = invoice, amount = "5.00", method = "cash", warehouseId = shop.Warehouse });
        Assert.Equal(today, unsaid.GetProperty("paymentDate").GetString());

        // The office still names the date, and may name an earlier one.
        await AssertProblemAsync(
            HttpStatusCode.BadRequest,
            "payments.date_invalid",
            await BffHarness.PostJsonAsync(company.Client, "/api/payments/payments", new { invoiceId = invoice, amount = "5.00", method = "bank" }));
        var old = await CreatedAsync(company.Client, "/api/payments/payments", Payment(yesterday));

        // Undoing a payment of an earlier day is written today, not on that day.
        var reverse = $"/api/payments/payments/{old}/reverse";
        await AssertProblemAsync(
            HttpStatusCode.Conflict, MoneyDateNotToday, await BffHarness.PostJsonAsync(member, reverse, new { date = yesterday, reason = "Typed twice" }));
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.PostJsonAsync(member, reverse, new { date = today, reason = "Typed twice" })).StatusCode);

        // Money given back by bank.
        await CreatedAsync(company.Client, "/api/payments/payments", new { invoiceId = invoice, amount = "85.00", method = "bank", paymentDate = yesterday });
        var note = await CreatedAsync(
            company.Client,
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = yesterday, lines = new[] { new { invoiceLineId = posted.GetProperty("lines")[0].GetProperty("id").GetGuid(), quantity = "2" } } });
        await company.PostAndReadAsync(note);
        object Refund(string? date) => new { invoiceId = invoice, amount = "5.00", method = "bank", refundDate = date };
        await AssertProblemAsync(
            HttpStatusCode.Conflict, MoneyDateNotToday, await BffHarness.PostJsonAsync(member, "/api/payments/refunds", Refund(yesterday), Key()));
        foreach (var date in new[] { today, null })
        {
            var given = await BffHarness.PostJsonAsync(member, "/api/payments/refunds", Refund(date), Key());
            Assert.Equal(HttpStatusCode.Created, given.StatusCode);
            Assert.Equal(today, (await given.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("paymentDate").GetString());
        }

        // An expense from the till, and its undo.
        object Spent(string? date) => new { date, category = "other", method = "cash", amount = "5.00", warehouseId = shop.Warehouse };
        await AssertProblemAsync(
            HttpStatusCode.Conflict, MoneyDateNotToday, await BffHarness.PostJsonAsync(member, "/api/payments/expenses", Spent(yesterday), Key()));
        foreach (var date in new[] { today, null })
        {
            var response = await BffHarness.PostJsonAsync(member, "/api/payments/expenses", Spent(date), Key());
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(today, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("date").GetString());
        }

        // Cash moved to another shop, and the owner's money.
        var second = await company.CreateWarehouseAsync("DATE-B");
        foreach (var (path, body) in new (string, Func<string?, object>)[]
        {
            (MoneyMoveCalls.Transfers, date => MoneyMoveCalls.TransferBody(Place.Till(shop.Warehouse), Place.Till(second), "5.00", date)),
            (MoneyMoveCalls.OwnerMoney, date => new { date, direction = "in", method = "cash", amount = "5.00", warehouseId = shop.Warehouse }),
        })
        {
            await AssertProblemAsync(HttpStatusCode.Conflict, MoneyDateNotToday, await BffHarness.PostJsonAsync(member, path, body(yesterday), Key()));
            var response = await BffHarness.PostJsonAsync(member, path, body(null), Key());
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(today, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("date").GetString());
        }

        var expense = await company.SpentAsync(yesterday, shop: shop.Warehouse);
        await AssertProblemAsync(
            HttpStatusCode.Conflict,
            MoneyDateNotToday,
            await BffHarness.PostJsonAsync(member, $"/api/payments/expenses/{expense}/reverse", new { date = yesterday, reason = "Typed twice" }, Key()));
        Assert.Equal(
            HttpStatusCode.Created,
            (await BffHarness.PostJsonAsync(member, $"/api/payments/expenses/{expense}/reverse", new { date = today, reason = "Typed twice" }, Key())).StatusCode);
    }

    [Fact]
    public async Task A_limited_member_receives_goods_on_todays_date_only()
    {
        var shop = await ShopOfTodayAsync("date-stock");
        var (company, member, today, yesterday) = (shop.Company, shop.Member, shop.Today, shop.Yesterday);
        object Receipt(string? date) => new
        {
            warehouseId = shop.Warehouse,
            documentDate = date,
            lines = new[] { new { productId = shop.Product, quantity = "1", unitCost = "10" } },
        };
        async Task<string?> HeldAsync() =>
            (await ReadAsync(company.Client, $"/api/inventory/balances?warehouseId={shop.Warehouse}&productId={shop.Product}")).GetProperty("quantity").GetString();

        var before = await HeldAsync();
        await AssertProblemAsync(
            HttpStatusCode.Conflict, "inventory.date_not_today", await BffHarness.PostJsonAsync(member, "/api/inventory/receipts", Receipt(yesterday)));
        Assert.Equal(before, await HeldAsync());
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.PostJsonAsync(member, "/api/inventory/receipts", Receipt(today))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.PostJsonAsync(member, "/api/inventory/receipts", Receipt(null))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await company.PostJsonAsync("/api/inventory/receipts", Receipt(yesterday))).StatusCode);

        // A saved receipt carries its date (ERPCO-1071): today's only for this member too.
        object Draft(string? date) => new { kind = "receipt", warehouseId = shop.Warehouse, documentDate = date };
        const string Drafts = "/api/inventory/documents/drafts";
        await AssertProblemAsync(HttpStatusCode.Conflict, "inventory.date_not_today", await BffHarness.PostJsonAsync(member, Drafts, Draft(yesterday)));
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.PostJsonAsync(member, Drafts, Draft(today))).StatusCode);
    }

    private static Task<JsonElement> ReadAsync(HttpClient browser, string path) => browser.GetFromJsonAsync<JsonElement>(path, Ct);

    private static async Task<JsonElement> ReadCreatedAsync(HttpClient browser, string path, object body)
    {
        var response = await BffHarness.PostJsonAsync(browser, path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    [Fact]
    public async Task A_limited_member_takes_money_on_an_order_on_todays_date_only()
    {
        var shop = await ShopOfTodayAsync("date-advance");
        await shop.Company.MapAdvancesAsync();
        await shop.Company.StopVatAsync("2026-01-01");
        var order = await shop.Company.AdvanceOrderAsync(shop.Customer, shop.Warehouse, shop.Product, "4", "25.00");

        await AssertProblemAsync(HttpStatusCode.Conflict, MoneyDateNotToday, await AdvanceCalls.TakeAsync(shop.Member, order, "5.00", date: shop.Yesterday));
        Assert.Empty((await shop.Company.AdvancesAsync(order)).GetProperty("rows").EnumerateArray());
        foreach (var date in new[] { shop.Today, null })
        {
            var taken = await AdvanceCalls.TakeAsync(shop.Member, order, "5.00", date: date);
            Assert.Equal(HttpStatusCode.Created, taken.StatusCode);
            Assert.Equal(shop.Today, (await taken.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("date").GetString());
        }
    }

    /// <summary>A company with one shop holding goods, and a member of that shop who holds every permission.</summary>
    private async Task<DatedShop> ShopOfTodayAsync(string prefix)
    {
        var company = SalesHarness.OnHost(_harness, prefix);
        await company.InitializeAsync();
        var warehouse = await company.CreateWarehouseAsync("SHOPA");
        var customer = await company.CreateCustomerAsync();
        var product = await company.CreateProductAsync("DAY-1");
        await company.ReceiveAsync(warehouse, product, 50m, 10m);

        var seller = await MemberAsync(_harness, company.Client, "Sales");
        var every = _harness.Factory.Services.GetRequiredService<PermissionSet>().All;
        await GrantAsync(_harness, company.Client, seller.Email, [.. every]);
        await RestrictAsync(_harness, seller.Email, warehouse);
        return new DatedShop(company, seller.Browser, warehouse, customer, product, company.Today, company.TodayPlus(-1));
    }

    private sealed record DatedShop(
        SalesHarness Company, HttpClient Member, Guid Warehouse, Guid Customer, Guid Product, string Today, string Yesterday);
}
