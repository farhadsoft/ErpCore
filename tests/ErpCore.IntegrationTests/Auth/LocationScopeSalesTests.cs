using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>The two-shop checks of the Filtered routes of sales, payments and search (GH #620).</summary>
public sealed partial class LocationScopeTests
{
    /// <summary>The company's date: a member limited to shops writes on no other (decisions 94 and 149).</summary>
    private string _day = string.Empty;

    /// <summary>
    /// A member of shop A works with A's documents. B's are absent from lists, pages and files, not found one by one, and refused as
    /// the target of a write, which then changes nothing. A new Filtered route needs a row here.
    /// </summary>
    [Fact]
    public async Task Every_filtered_route_keeps_a_limited_member_to_their_shops()
    {
        var company = SalesHarness.OnHost(_harness, "scope-sales");
        await company.InitializeAsync();
        _day = company.Today;
        await company.MapExpensesAsync();
        await company.MapAdvancesAsync();
        var ownWarehouse = await company.CreateWarehouseAsync("SHOPA");
        var otherWarehouse = await company.CreateWarehouseAsync("SHOPB");
        var customer = await company.CreateCustomerAsync("Kappa Trade", "1111111111", "buyer@kappa.example");
        var product = await company.CreateProductAsync("KAP-1");
        var service = await company.CreateProductAsync("SRV-1", "service");
        await company.ReceiveAsync(ownWarehouse, product, 50m, 10m);
        await company.ReceiveAsync(otherWarehouse, product, 50m, 10m);

        // Shop B after shop A, so B's documents are the newest: a page filled before the filter would hold them.
        var own = await ShopAsync(company, ownWarehouse, customer, product, service);
        var other = await ShopAsync(company, otherWarehouse, customer, product, service);
        var unplaced = await OrderAsync(company, null, customer, product);

        var ownExpense = await company.SpentAsync(_day, shop: ownWarehouse);
        var otherExpense = await company.SpentAsync(_day, shop: otherWarehouse);
        var bankExpense = await company.SpentAsync(_day, method: "bank");

        // Between the two shops, and one of each shop with the bank; the owner's money in each till and in the bank.
        await company.MapOwnerMoneyAsync();
        var (ownTill, otherTill) = (Place.Till(ownWarehouse), Place.Till(otherWarehouse));
        var sharedTransfer = await company.MovedAsync(otherTill, ownTill);
        var ownTransfer = await company.MovedAsync(ownTill, Place.Bank);
        var otherTransfer = await company.MovedAsync(otherTill, Place.Bank);
        var ownOwner = await company.OwnerMovedAsync("in", shop: ownWarehouse);
        var otherOwner = await company.OwnerMovedAsync("in", shop: otherWarehouse);
        var bankOwner = await company.OwnerMovedAsync("in", method: "bank");

        await company.OpenForShopsAsync("utilities");

        // Money on an order is dated today and only a company without VAT takes it; the documents above keep their VAT.
        await company.StopVatAsync(company.Today);
        var otherAdvance = await company.TakenAsync(other.Orders[0], "5.00");

        // One order of each shop whose invoice used 5.00 of its money. It is dated yesterday, so its sale is also one at an older price.
        (own, var ownUse, var ownUsed) = await WithUseAsync(own, ownWarehouse);
        (other, var otherUse, var otherUsed) = await WithUseAsync(other, otherWarehouse);

        // And one of shop A that holds money, as other.Orders[0] does in shop B.
        var holding = await company.AdvanceOrderAsync(customer, ownWarehouse, product);
        own = own with { Orders = [.. own.Orders, holding] };
        var ownAdvance = await company.TakenAsync(holding, "5.00");

        async Task<(Shop Shop, Guid Application, Guid Taken)> WithUseAsync(Shop shop, Guid warehouse)
        {
            var order = await company.AdvanceOrderAsync(customer, warehouse, product, date: company.TodayPlus(-1));
            var taken = await company.TakenAsync(order, "5.00");
            var (invoice, application) = await company.UsedAsync(order, "1");
            return (shop with { Orders = [.. shop.Orders, order], Invoices = [.. shop.Invoices, invoice] }, application, taken);
        }

        var seller = await MemberAsync(_harness, company.Client, "Sales");
        var every = _harness.Factory.Services.GetRequiredService<PermissionSet>().All;
        await GrantAsync(_harness, company.Client, seller.Email, [.. every]);
        await RestrictAsync(_harness, seller.Email, ownWarehouse);
        var member = seller.Browser;

        List<string> wrong = [];

        async Task AnswersAsync(string what, HttpResponseMessage response, HttpStatusCode status, string? code = null)
        {
            var actual = await CodeAsync(response);
            if (response.StatusCode != status || (code is not null && actual != code))
            {
                wrong.Add($"{what}: {(int)response.StatusCode} {actual}, expected {(int)status} {code}");
            }
        }

        async Task GetsAsync(string path, HttpStatusCode status, string? code = null) =>
            await AnswersAsync($"GET {path}", await member.GetAsync(path, Ct), status, code);

        async Task PostsAsync(string what, string path, object body, HttpStatusCode status, string? code = null) =>
            await AnswersAsync($"{what}: POST {path}", await BffHarness.PostJsonAsync(member, path, body), status, code);

        async Task PostsWithKeyAsync(string what, string path, object body, HttpStatusCode status, string? code = null) =>
            await AnswersAsync($"{what}: POST {path}", await BffHarness.PostJsonAsync(member, path, body, Key()), status, code);

        // 7777.77 is in no till here, so the count has a difference to explain.
        async Task<Guid> CountedAsync(HttpClient browser, Guid shop)
        {
            var counted = await BffHarness.PostJsonAsync(browser, "/api/payments/till-counts", new { warehouseId = shop, counted = "7777.77" }, Key());
            Assert.True(counted.StatusCode == HttpStatusCode.Created, await counted.Content.ReadAsStringAsync(Ct));
            return (await counted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        }

        async Task PutsAsync(string what, string path, object body, HttpStatusCode status, string? code = null) =>
            await AnswersAsync($"{what}: PUT {path}", await BffHarness.PutJsonAsync(member, path, body), status, code);

        async Task ListsRowsAsync(string path, params Guid[] expected)
        {
            var listed = await member.GetFromJsonAsync<JsonElement>(path, Ct);
            Assert.Equal(expected.Order(), listed.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()).Order());
        }

        async Task ListsAsync(string path, params Guid[] expected)
        {
            var listed = await IdsAsync(member, path);
            if (!listed.Order().SequenceEqual(expected.Order()))
            {
                wrong.Add($"GET {path}: {listed.Count} rows, expected {expected.Length}: {string.Join(",", listed.Except(expected))} extra");
            }
        }

        async Task FileHoldsAsync(string path, IEnumerable<Guid> shown, IEnumerable<Guid> hidden)
        {
            using var response = await member.GetAsync(path, Ct);
            var file = await response.Content.ReadAsStringAsync(Ct);
            if (response.StatusCode != HttpStatusCode.OK
                || shown.Any(id => !file.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase))
                || hidden.Any(id => file.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase)))
            {
                wrong.Add($"GET {path}: {(int)response.StatusCode}, not exactly the member's rows");
            }
        }

        async Task<int> VersionAsync(string path) =>
            (await company.Client.GetFromJsonAsync<JsonElement>(path, Ct)).GetProperty("version").GetInt32();

        const string OutOfScope = DataScopeMiddleware.OutOfScopeCode;
        const string NoOrder = "sales.order_not_found";
        const string NoInvoice = "sales.invoice_not_found";
        const string NoReceivable = "payments.invoice_not_found";
        const string NoAdvanceOrder = "payments.order_not_found";
        var lines = new[] { Line(product) };

        // Reads first, then writes: the lists are compared with the documents made above.
        var checks = new Dictionary<string, Func<Task>>(StringComparer.Ordinal)
        {
            ["GET /sales/orders"] = async () =>
            {
                await ListsAsync("/api/sales/orders", [.. own.Orders]);
                await ListsAsync("/api/sales/orders?q=Kappa", [.. own.Orders]);
                await ListsAsync("/api/sales/orders?limit=1", own.Orders[^1]);
                await ListsAsync($"/api/sales/orders?limit=1&cursor={own.Orders[^1]}", own.Orders[^2]);
            },
            ["GET /sales/orders/export"] = () => FileHoldsAsync("/api/sales/orders/export?format=csv", own.Orders, [.. other.Orders, unplaced]),
            ["GET /sales/orders/{id:guid}"] = async () =>
            {
                await GetsAsync($"/api/sales/orders/{own.Orders[0]}", HttpStatusCode.OK);
                await GetsAsync($"/api/sales/orders/{other.Orders[0]}", HttpStatusCode.NotFound, NoOrder);
                await GetsAsync($"/api/sales/orders/{unplaced}", HttpStatusCode.NotFound, NoOrder);
            },
            ["GET /sales/old-price-sales"] = async () =>
            {
                Assert.Equal([other.Invoices[^1], own.Invoices[^1]], await SoldAtOlderPriceAsync(company.Client));
                Assert.Equal([own.Invoices[^1]], await SoldAtOlderPriceAsync(member));
                Assert.Equal([other.Invoices[^1]], await SoldAtOlderPriceAsync(company.Client, $"?warehouseId={otherWarehouse}"));
                Assert.Empty(await SoldAtOlderPriceAsync(member, $"?warehouseId={otherWarehouse}"));

                static async Task<List<Guid>> SoldAtOlderPriceAsync(HttpClient browser, string query = "") =>
                    [.. (await browser.GetFromJsonAsync<JsonElement>($"/api/sales/old-price-sales{query}", Ct)).EnumerateArray().Select(row => row.GetProperty("invoiceId").GetGuid())];
            },
            ["GET /sales/invoices"] = async () =>
            {
                await ListsAsync("/api/sales/invoices", [.. own.Invoices]);
                await ListsAsync("/api/sales/invoices?q=Kappa", [.. own.Invoices]);
                await ListsAsync($"/api/sales/invoices?warehouseId={otherWarehouse}");
                await ListsAsync("/api/sales/invoices?limit=1", own.Invoices[^1]);
                await ListsAsync($"/api/sales/invoices?limit=1&cursor={own.Invoices[^1]}", own.Invoices[^2]);
            },
            ["GET /sales/invoices/drafts/count"] = async () =>
            {
                var listed = await IdsAsync(member, "/api/sales/invoices?status=draft&limit=200");
                Assert.NotEmpty(listed);
                Assert.Empty(listed.Except(own.Invoices));
                Assert.Equal(listed.Count, (await member.GetFromJsonAsync<JsonElement>("/api/sales/invoices/drafts/count", Ct)).GetProperty("count").GetInt32());
            },
            ["GET /sales/invoices/export"] = () => FileHoldsAsync("/api/sales/invoices/export?format=csv", own.Invoices, other.Invoices),
            ["GET /sales/invoices/{id:guid}"] = async () =>
            {
                await GetsAsync($"/api/sales/invoices/{own.Posted}", HttpStatusCode.OK);
                await GetsAsync($"/api/sales/invoices/{other.Posted}", HttpStatusCode.NotFound, NoInvoice);
            },
            ["GET /sales/invoices/{id:guid}/availability"] = async () =>
            {
                await GetsAsync($"/api/sales/invoices/{own.Draft}/availability", HttpStatusCode.OK);
                await GetsAsync($"/api/sales/invoices/{other.Draft}/availability", HttpStatusCode.NotFound, NoInvoice);
            },
            ["GET /sales/invoices/{id:guid}/pdf"] = async () =>
            {
                await GetsAsync($"/api/sales/invoices/{own.Posted}/pdf", HttpStatusCode.OK);
                await GetsAsync($"/api/sales/invoices/{other.Posted}/pdf", HttpStatusCode.NotFound, NoInvoice);
            },
            ["GET /sales/invoices/{id:guid}/pdf-preview"] = async () =>
            {
                await GetsAsync($"/api/sales/invoices/{own.Draft}/pdf-preview", HttpStatusCode.OK);
                await GetsAsync($"/api/sales/invoices/{other.Draft}/pdf-preview", HttpStatusCode.NotFound, NoInvoice);
            },
            ["GET /payments/payments"] = async () =>
            {
                await ListsAsync("/api/payments/payments", own.Payment, own.ReturnedPayment, own.Refund, ownUsed, ownAdvance);
                await ListsAsync($"/api/payments/payments?invoiceId={own.Posted}", own.Payment);
                await ListsAsync($"/api/payments/payments?invoiceId={own.Returned}", own.ReturnedPayment, own.Refund);
                await ListsAsync($"/api/payments/payments?invoiceId={other.Posted}");
                await ListsAsync($"/api/payments/payments?invoiceId={other.Returned}");
            },
            // The end of a shop's day (decision 183): the own shop answers, another shop and no shop are refused.
            ["GET /payments/day-totals"] = async () =>
            {
                await GetsAsync($"/api/payments/day-totals?warehouseId={ownWarehouse}", HttpStatusCode.OK);
                await GetsAsync($"/api/payments/day-totals?warehouseId={otherWarehouse}", HttpStatusCode.Forbidden, OutOfScope);
                await GetsAsync("/api/payments/day-totals", HttpStatusCode.Forbidden, OutOfScope);
            },
            ["GET /payments/day-totals/till"] = async () =>
            {
                await GetsAsync($"/api/payments/day-totals/till?warehouseId={ownWarehouse}", HttpStatusCode.OK);
                await GetsAsync($"/api/payments/day-totals/till?warehouseId={otherWarehouse}", HttpStatusCode.Forbidden, OutOfScope);
            },
            ["GET /payments/day-totals/unpaid"] = async () =>
            {
                await GetsAsync($"/api/payments/day-totals/unpaid?warehouseId={ownWarehouse}", HttpStatusCode.OK);
                await GetsAsync($"/api/payments/day-totals/unpaid?warehouseId={otherWarehouse}", HttpStatusCode.Forbidden, OutOfScope);
            },
            ["GET /payments/receivables"] = async () =>
            {
                var balances = await member.GetFromJsonAsync<JsonElement>(
                    $"/api/payments/receivables?invoiceId={own.Posted}&invoiceId={other.Posted}", Ct);
                Assert.Equal(own.Posted, Assert.Single(balances.EnumerateArray()).GetProperty("invoiceId").GetGuid());
            },
            ["GET /payments/payments/export"] = () => FileHoldsAsync(
                "/api/payments/payments/export?format=csv",
                [own.Payment, own.ReturnedPayment, own.Refund, ownUsed, ownAdvance],
                [other.Payment, other.ReturnedPayment, other.Refund, otherUsed, otherAdvance]),
            ["GET /payments/payments/totals"] = async () =>
            {
                foreach (var (query, rows) in new[]
                {
                    ("", 5), ($"?invoiceId={own.Posted}", 1), ($"?invoiceId={other.Posted}", 0), ($"?invoiceId={other.Returned}", 0),
                })
                {
                    var totals = await member.GetFromJsonAsync<JsonElement>($"/api/payments/payments/totals{query}", Ct);
                    Assert.Equal(rows, totals.GetProperty("count").GetInt32());
                }
            },
            ["GET /payments/advances/held"] = async () =>
            {
                var held = await member.GetFromJsonAsync<JsonElement>("/api/payments/advances/held", Ct);
                Assert.Equal("5.00", held.GetProperty("total").GetString());
                Assert.Equal([holding], held.GetProperty("orders").EnumerateArray().Select(order => order.GetProperty("orderId").GetGuid()));
            },
            ["GET /payments/receivables/{invoiceId:guid}"] = async () =>
            {
                await GetsAsync($"/api/payments/receivables/{own.Posted}", HttpStatusCode.OK);
                await GetsAsync($"/api/payments/receivables/{other.Posted}", HttpStatusCode.NotFound, NoReceivable);
            },
            ["GET /payments/payments/{id:guid}/take"] = async () =>
            {
                await GetsAsync($"/api/payments/payments/{own.Payment}/take", HttpStatusCode.OK);
                await GetsAsync($"/api/payments/payments/{other.Payment}/take", HttpStatusCode.NotFound, "payments.payment_not_found");
            },
            ["GET /payments/customers/{id:guid}/debt"] = async () =>
            {
                var owes = await member.GetFromJsonAsync<JsonElement>($"/api/payments/customers/{customer}/debt", Ct);
                var shown = owes.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()).ToList();
                Assert.NotEmpty(shown);
                Assert.Empty(shown.Except(own.Invoices));
                Assert.NotEqual(owes.GetProperty("total").GetString(), owes.GetProperty("here").GetString());
            },
            ["POST /payments/customers/{id:guid}/payment"] = async () =>
            {
                var path = $"/api/payments/customers/{customer}/payment";
                await PostsWithKeyAsync("into the other shop's till", path, new { method = "cash", amount = "1.00", warehouseId = otherWarehouse }, HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("by bank", path, new { method = "bank", amount = "1.00" }, HttpStatusCode.Conflict, "payments.customer_bank_not_here");
                await PostsWithKeyAsync("own", path, new { method = "cash", amount = "1.00" }, HttpStatusCode.Created);
            },
            ["GET /search/"] = async () =>
            {
                if (!(await DocumentsAsync(member, own.Number)).SequenceEqual([own.Posted]) || (await DocumentsAsync(member, other.Number)).Count != 0)
                {
                    wrong.Add("GET /api/search: not exactly the member's documents");
                }

                Assert.Single((await SearchAsync(member, "Kappa")).GetProperty("customers").EnumerateArray());
                Assert.Single((await SearchAsync(member, "KAP-1")).GetProperty("products").EnumerateArray());
                Assert.Equal([other.Posted], await DocumentsAsync(company.Client, other.Number));
            },
            ["POST /sales/orders"] = async () =>
            {
                await PostsAsync("own", "/api/sales/orders", OrderBody(ownWarehouse, customer, product), HttpStatusCode.Created);
                await PostsAsync("other shop", "/api/sales/orders", OrderBody(otherWarehouse, customer, product), HttpStatusCode.Forbidden, OutOfScope);
                await PostsAsync("no shop", "/api/sales/orders", OrderBody(null, customer, product), HttpStatusCode.Forbidden, OutOfScope);
            },
            ["PUT /sales/orders/{id:guid}"] = async () =>
            {
                var path = $"/api/sales/orders/{own.Orders[0]}";
                var version = await VersionAsync(path);
                await PutsAsync("other shop's order", $"/api/sales/orders/{other.Orders[0]}", OrderBody(ownWarehouse, customer, product, 1), HttpStatusCode.NotFound, NoOrder);
                await PutsAsync("moved to the other shop", path, OrderBody(otherWarehouse, customer, product, version), HttpStatusCode.Forbidden, OutOfScope);
                await PutsAsync("shop cleared", path, OrderBody(null, customer, product, version), HttpStatusCode.Forbidden, OutOfScope);
                await PutsAsync("own", path, OrderBody(ownWarehouse, customer, product, version), HttpStatusCode.OK);
            },
            ["DELETE /sales/orders/{id:guid}"] = async () =>
            {
                await AnswersAsync("delete other", await SendAsync(member, "DELETE", $"/api/sales/orders/{other.Orders[1]}"), HttpStatusCode.NotFound, NoOrder);
                await AnswersAsync("delete own", await SendAsync(member, "DELETE", $"/api/sales/orders/{own.Orders[1]}"), HttpStatusCode.NoContent);
            },
            ["POST /sales/orders/{id:guid}/invoice"] = async () =>
            {
                await PostsAsync("other shop's order", $"/api/sales/orders/{other.Orders[2]}/invoice", new { issueDate = _day, warehouseId = ownWarehouse }, HttpStatusCode.NotFound, NoOrder);
                await PostsAsync("into the other shop", $"/api/sales/orders/{own.Orders[2]}/invoice", new { issueDate = _day, warehouseId = otherWarehouse }, HttpStatusCode.Forbidden, OutOfScope);
                await PostsAsync("own", $"/api/sales/orders/{own.Orders[2]}/invoice", new { issueDate = _day }, HttpStatusCode.Created);
            },
            ["POST /sales/orders/{id:guid}/transfer"] = async () =>
            {
                object Send(Guid from) => new { fromWarehouseId = from, lines = new[] { new { productId = product, quantity = "1" } } };
                await PostsWithKeyAsync("out of the other shop", $"/api/sales/orders/{own.Orders[2]}/transfer", Send(otherWarehouse), HttpStatusCode.Forbidden, OutOfScope);

                // The target is the order's shop and is not checked: goods are sent to a shop, nothing is read from it.
                await PostsWithKeyAsync("own goods to the other shop", $"/api/sales/orders/{other.Orders[2]}/transfer", Send(ownWarehouse), HttpStatusCode.Created);
            },
            ["POST /sales/orders/{id:guid}/mark-for-deletion"] = async () =>
            {
                await PostsAsync("other", $"/api/sales/orders/{other.Orders[0]}/mark-for-deletion", new { }, HttpStatusCode.NotFound, NoOrder);
                await PostsAsync("own", $"/api/sales/orders/{own.Orders[0]}/mark-for-deletion", new { }, HttpStatusCode.OK);
            },
            ["POST /sales/orders/{id:guid}/unmark-for-deletion"] = async () =>
            {
                await PostsAsync("other", $"/api/sales/orders/{other.Orders[0]}/unmark-for-deletion", new { }, HttpStatusCode.NotFound, NoOrder);
                await PostsAsync("own", $"/api/sales/orders/{own.Orders[0]}/unmark-for-deletion", new { }, HttpStatusCode.OK);
            },
            ["POST /sales/invoices"] = async () =>
            {
                await PostsAsync("own", "/api/sales/invoices", InvoiceBody(ownWarehouse, customer, lines), HttpStatusCode.Created);
                await PostsAsync("other shop", "/api/sales/invoices", InvoiceBody(otherWarehouse, customer, lines), HttpStatusCode.Forbidden, OutOfScope);
                await PostsAsync("no shop", "/api/sales/invoices", InvoiceBody(null, customer, [Line(service)]), HttpStatusCode.Forbidden, OutOfScope);
            },
            ["POST /sales/invoices/preview"] = async () =>
            {
                await PostsAsync("own", "/api/sales/invoices/preview", InvoiceBody(ownWarehouse, customer, lines), HttpStatusCode.OK);
                await PostsAsync("not chosen yet", "/api/sales/invoices/preview", InvoiceBody(null, customer, lines), HttpStatusCode.OK);
                await PostsAsync("other shop", "/api/sales/invoices/preview", InvoiceBody(otherWarehouse, customer, lines), HttpStatusCode.Forbidden, OutOfScope);
            },
            ["POST /sales/invoices/stock-check"] = async () =>
            {
                await PostsAsync("own", "/api/sales/invoices/stock-check", InvoiceBody(ownWarehouse, customer, lines), HttpStatusCode.NoContent);
                await PostsAsync("not chosen yet", "/api/sales/invoices/stock-check", InvoiceBody(null, customer, lines), HttpStatusCode.NoContent);
                await PostsAsync("other shop", "/api/sales/invoices/stock-check", InvoiceBody(otherWarehouse, customer, lines), HttpStatusCode.Forbidden, OutOfScope);
            },
            ["POST /sales/invoices/{id:guid}/stock-check"] = async () =>
            {
                await PostsAsync("own", $"/api/sales/invoices/{own.Draft}/stock-check", new { }, HttpStatusCode.NoContent);
                await PostsAsync("other", $"/api/sales/invoices/{other.Draft}/stock-check", new { }, HttpStatusCode.NotFound, NoInvoice);
            },
            ["PUT /sales/invoices/{id:guid}"] = async () =>
            {
                var path = $"/api/sales/invoices/{own.Draft}";
                var version = await VersionAsync(path);
                await PutsAsync("other shop's draft", $"/api/sales/invoices/{other.Draft}", InvoiceBody(ownWarehouse, customer, lines, 1), HttpStatusCode.NotFound, NoInvoice);
                await PutsAsync("moved to the other shop", path, InvoiceBody(otherWarehouse, customer, lines, version), HttpStatusCode.Forbidden, OutOfScope);
                await PutsAsync(
                    "shop left out of a services draft",
                    $"/api/sales/invoices/{own.ServiceDraft}",
                    InvoiceBody(null, customer, [Line(service)], await VersionAsync($"/api/sales/invoices/{own.ServiceDraft}")),
                    HttpStatusCode.Forbidden,
                    OutOfScope);
                await PutsAsync("own", path, InvoiceBody(ownWarehouse, customer, lines, version), HttpStatusCode.OK);
            },
            ["POST /sales/invoices/{id:guid}/credit-notes"] = async () =>
            {
                await PostsAsync("other shop's invoice", $"/api/sales/invoices/{other.Posted}/credit-notes", CreditBody(other.PostedLine), HttpStatusCode.NotFound, NoInvoice);
                await PostsAsync("own", $"/api/sales/invoices/{own.Posted}/credit-notes", CreditBody(own.PostedLine), HttpStatusCode.Created);
            },
            ["POST /sales/invoices/{id:guid}/credit-notes/preview"] = async () =>
            {
                await PostsAsync("other shop's invoice", $"/api/sales/invoices/{other.Posted}/credit-notes/preview", CreditBody(other.PostedLine), HttpStatusCode.NotFound, NoInvoice);
                await PostsAsync("own", $"/api/sales/invoices/{own.Posted}/credit-notes/preview", CreditBody(own.PostedLine), HttpStatusCode.OK);
            },
            ["POST /sales/invoices/{id:guid}/mark-for-deletion"] = async () =>
            {
                await PostsAsync("other", $"/api/sales/invoices/{other.Draft}/mark-for-deletion", new { }, HttpStatusCode.NotFound, NoInvoice);
                await PostsAsync("own", $"/api/sales/invoices/{own.Draft}/mark-for-deletion", new { }, HttpStatusCode.OK);
            },
            ["POST /sales/invoices/{id:guid}/unmark-for-deletion"] = async () =>
            {
                await PostsAsync("other", $"/api/sales/invoices/{other.Draft}/unmark-for-deletion", new { }, HttpStatusCode.NotFound, NoInvoice);
                await PostsAsync("own", $"/api/sales/invoices/{own.Draft}/unmark-for-deletion", new { }, HttpStatusCode.OK);
            },
            ["POST /sales/invoices/{id:guid}/post"] = async () =>
            {
                await PostsAsync("other", $"/api/sales/invoices/{other.Draft}/post", new { }, HttpStatusCode.NotFound, NoInvoice);
                await PostsAsync("own", $"/api/sales/invoices/{own.Draft}/post", new { }, HttpStatusCode.OK);
            },
            ["POST /sales/invoices/{id:guid}/send"] = async () =>
            {
                await PostsAsync("other", $"/api/sales/invoices/{other.Posted}/send", new { }, HttpStatusCode.NotFound, NoInvoice);
                await PostsAsync("own", $"/api/sales/invoices/{own.Posted}/send", new { }, HttpStatusCode.Accepted);
            },
            ["GET /payments/expenses"] = async () =>
            {
                // The totals count the member's rows only: another shop's sum is as telling as its rows.
                foreach (var query in new[] { "", $"?warehouseId={otherWarehouse}" })
                {
                    var listed = await member.GetFromJsonAsync<JsonElement>($"/api/payments/expenses{query}", Ct);
                    var ids = listed.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("id").GetGuid());
                    Assert.Equal(query.Length == 0 ? [ownExpense] : [], ids);
                    Assert.Equal(query.Length == 0 ? "10.00" : "0.00", listed.GetProperty("total").GetString());
                }
            },
            ["POST /payments/expenses"] = async () =>
            {
                await PostsWithKeyAsync("from the other shop's till", "/api/payments/expenses", ExpenseBody("cash", otherWarehouse), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("from the company's bank", "/api/payments/expenses", ExpenseBody("bank"), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("own", "/api/payments/expenses", ExpenseBody("cash", ownWarehouse), HttpStatusCode.Created);
            },
            ["GET /payments/transfers"] = async () =>
            {
                // Money that came into the own till is seen, and undone only by a member who has both ends.
                await ListsRowsAsync(MoneyMoveCalls.Transfers, sharedTransfer, ownTransfer);
                await ListsRowsAsync($"{MoneyMoveCalls.Transfers}?warehouseId={otherWarehouse}", sharedTransfer);
            },
            ["POST /payments/transfers"] = async () =>
            {
                const string Path = MoneyMoveCalls.Transfers;
                await PostsWithKeyAsync("from the other shop's till", Path, MoveBody(otherTill, ownTill), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("from the bank", Path, MoveBody(Place.Bank, ownTill), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("from no shop", Path, MoveBody(Place.Nowhere, ownTill), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("to the bank", Path, MoveBody(ownTill, Place.Bank), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("own to the other shop", Path, MoveBody(ownTill, otherTill), HttpStatusCode.Created);
            },
            ["POST /payments/transfers/{id:guid}/reverse"] = async () =>
            {
                const string Path = MoneyMoveCalls.Transfers;
                await PostsWithKeyAsync("other", $"{Path}/{otherTransfer}/reverse", UndoBody(), HttpStatusCode.NotFound, "payments.move_not_found");
                await PostsWithKeyAsync("shared", $"{Path}/{sharedTransfer}/reverse", UndoBody(), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("own with the bank", $"{Path}/{ownTransfer}/reverse", UndoBody(), HttpStatusCode.Forbidden, OutOfScope);
            },
            ["GET /payments/owner-money"] = async () =>
            {
                await ListsRowsAsync(MoneyMoveCalls.OwnerMoney, ownOwner);
                await ListsRowsAsync($"{MoneyMoveCalls.OwnerMoney}?warehouseId={otherWarehouse}");
            },
            ["POST /payments/owner-money"] = async () =>
            {
                const string Path = MoneyMoveCalls.OwnerMoney;
                await PostsWithKeyAsync("the other shop's till", Path, OwnerBody("cash", otherWarehouse), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("the bank", Path, OwnerBody("bank"), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("own", Path, OwnerBody("cash", ownWarehouse), HttpStatusCode.Created);
            },
            ["POST /payments/owner-money/{id:guid}/reverse"] = async () =>
            {
                const string Path = MoneyMoveCalls.OwnerMoney;
                await PostsWithKeyAsync("other", $"{Path}/{otherOwner}/reverse", UndoBody(), HttpStatusCode.NotFound, "payments.move_not_found");
                await PostsWithKeyAsync("the bank's", $"{Path}/{bankOwner}/reverse", UndoBody(), HttpStatusCode.NotFound, "payments.move_not_found");
                await PostsWithKeyAsync("own", $"{Path}/{ownOwner}/reverse", UndoBody(), HttpStatusCode.Created);
            },
            ["GET /payments/tills"] = async () =>
            {
                // Neither the other till nor a sum that would give it away.
                var tills = await member.GetFromJsonAsync<JsonElement>("/api/payments/tills", Ct);
                Assert.Equal([ownWarehouse], tills.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("warehouseId").GetGuid()));
                Assert.Equal(JsonValueKind.Null, tills.GetProperty("total").ValueKind);
                Assert.Equal(JsonValueKind.Null, tills.GetProperty("bookBalance").ValueKind);
            },
            ["GET /payments/tills/today"] = async () =>
            {
                await GetsAsync($"/api/payments/tills/today?warehouseId={ownWarehouse}", HttpStatusCode.OK);
                await GetsAsync($"/api/payments/tills/today?warehouseId={otherWarehouse}", HttpStatusCode.Forbidden, OutOfScope);
                await GetsAsync("/api/payments/tills/today?noShop=true", HttpStatusCode.Forbidden, OutOfScope);
                await GetsAsync("/api/payments/tills/today", HttpStatusCode.Forbidden, OutOfScope);
            },
            ["GET /payments/till-counts"] = async () =>
            {
                // The administrator's count of each shop: the own till's is seen, whoever counted it.
                var counted = await CountedAsync(company.Client, ownWarehouse);
                await CountedAsync(company.Client, otherWarehouse);
                await ListsRowsAsync($"/api/payments/till-counts?warehouseId={ownWarehouse}", counted);
                var listed = await member.GetFromJsonAsync<JsonElement>("/api/payments/till-counts", Ct);
                Assert.Equal([ownWarehouse], listed.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("warehouseId").GetGuid()).Distinct());
                await GetsAsync($"/api/payments/till-counts?warehouseId={otherWarehouse}", HttpStatusCode.Forbidden, OutOfScope);
            },
            ["POST /payments/till-counts"] = async () =>
            {
                await PostsWithKeyAsync("the other shop's till", "/api/payments/till-counts", new { warehouseId = otherWarehouse, counted = "1.00" }, HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("own", "/api/payments/till-counts", new { warehouseId = ownWarehouse, counted = "1.00" }, HttpStatusCode.Created);
            },
            ["POST /payments/till-counts/{id:guid}/reason"] = async () =>
            {
                var other = await CountedAsync(company.Client, otherWarehouse);
                await PostsWithKeyAsync("the other shop's count", $"/api/payments/till-counts/{other}/reason", new { reason = "Change" }, HttpStatusCode.Forbidden, OutOfScope);
                var mine = await CountedAsync(member, ownWarehouse);
                await PostsWithKeyAsync("own", $"/api/payments/till-counts/{mine}/reason", new { reason = "Change" }, HttpStatusCode.Created);
            },
            ["GET /payments/shop-expenses"] = async () =>
            {
                var spent = await BffHarness.PostJsonAsync(member, "/api/payments/shop-expenses", ShopExpenseBody(), Key());
                Assert.Equal(HttpStatusCode.Created, spent.StatusCode);
                var row = await spent.Content.ReadFromJsonAsync<JsonElement>(Ct);

                // The other shop spends on the same day and the same article.
                await company.CreatedExpenseAsync(row.GetProperty("date").GetString()!, category: "utilities", shop: otherWarehouse);
                var listed = await member.GetFromJsonAsync<JsonElement>("/api/payments/shop-expenses", Ct);
                var shops = listed.GetProperty("rows").EnumerateArray().Select(found => found.GetProperty("warehouseId").GetGuid());
                Assert.Equal([ownWarehouse], shops.Distinct());
            },
            ["POST /payments/shop-expenses"] = async () =>
            {
                await PostsWithKeyAsync("from the other shop's till", "/api/payments/shop-expenses", ShopExpenseBody(otherWarehouse), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("own", "/api/payments/shop-expenses", ShopExpenseBody(), HttpStatusCode.Created);
            },
            ["POST /payments/expenses/{id:guid}/reverse"] = async () =>
            {
                await PostsWithKeyAsync("other", $"/api/payments/expenses/{otherExpense}/reverse", UndoBody(), HttpStatusCode.NotFound, "payments.expense_not_found");
                await PostsWithKeyAsync("the company's", $"/api/payments/expenses/{bankExpense}/reverse", UndoBody(), HttpStatusCode.NotFound, "payments.expense_not_found");
                await PostsWithKeyAsync("own", $"/api/payments/expenses/{ownExpense}/reverse", UndoBody(), HttpStatusCode.Created);
            },
            ["POST /payments/payments"] = async () =>
            {
                await PostsAsync("other shop's invoice", "/api/payments/payments", PaymentBody(other.Posted), HttpStatusCode.NotFound, NoReceivable);
                await PostsAsync("into the other shop's till", "/api/payments/payments", PaymentBody(own.Posted, otherWarehouse), HttpStatusCode.Forbidden, OutOfScope);
                await PostsAsync("own", "/api/payments/payments", PaymentBody(own.Posted), HttpStatusCode.Created);
            },
            ["POST /payments/refunds"] = async () =>
            {
                await PostsWithKeyAsync("other shop's invoice", "/api/payments/refunds", RefundBody(other.Returned), HttpStatusCode.NotFound, NoReceivable);
                await PostsWithKeyAsync("from the other shop's till", "/api/payments/refunds", RefundBody(own.Returned, otherWarehouse), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("own", "/api/payments/refunds", RefundBody(own.Returned), HttpStatusCode.Created);
            },
            ["POST /payments/refunds/{id:guid}/reverse"] = async () =>
            {
                await PostsWithKeyAsync("other", $"/api/payments/refunds/{other.Refund}/reverse", UndoBody(), HttpStatusCode.NotFound, "payments.refund_not_found");

                // Own invoice, but the money left the other shop's till. Cash is dated by the server, so the undo takes that date.
                var given = await BffHarness.PostJsonAsync(company.Client, "/api/payments/refunds", RefundBody(own.Returned, otherWarehouse), Key());
                Assert.Equal(HttpStatusCode.Created, given.StatusCode);
                var row = await given.Content.ReadFromJsonAsync<JsonElement>(Ct);
                await PostsWithKeyAsync(
                    "through the other shop's till",
                    $"/api/payments/refunds/{row.GetProperty("id").GetGuid()}/reverse",
                    UndoBody(row.GetProperty("paymentDate").GetString()!),
                    HttpStatusCode.Forbidden,
                    OutOfScope);
                await PostsWithKeyAsync("own", $"/api/payments/refunds/{own.Refund}/reverse", UndoBody(), HttpStatusCode.Created);
            },
            ["POST /payments/payments/{id:guid}/reverse"] = async () =>
            {
                await PostsAsync("other", $"/api/payments/payments/{other.Payment}/reverse", UndoBody(), HttpStatusCode.NotFound, "payments.payment_not_found");
                var taken = await CreatedAsync(company.Client, "/api/payments/payments", PaymentBody(own.Posted, otherWarehouse));
                await PostsAsync("through the other shop's till", $"/api/payments/payments/{taken}/reverse", UndoBody(), HttpStatusCode.Forbidden, OutOfScope);
                await PostsAsync("own", $"/api/payments/payments/{own.Payment}/reverse", UndoBody(), HttpStatusCode.Created);
            },
            ["GET /payments/orders/{orderId:guid}/advances"] = async () =>
            {
                await GetsAsync(AdvanceCalls.PathOf(other.Orders[0]), HttpStatusCode.NotFound, NoAdvanceOrder);
                await GetsAsync(AdvanceCalls.PathOf(unplaced), HttpStatusCode.NotFound, NoAdvanceOrder);
                await GetsAsync(AdvanceCalls.PathOf(own.Orders[0]), HttpStatusCode.OK);
            },
            ["POST /payments/orders/{orderId:guid}/advances"] = async () =>
            {
                await PostsWithKeyAsync("other", AdvanceCalls.PathOf(other.Orders[0]), AdvanceBody(), HttpStatusCode.NotFound, NoAdvanceOrder);
                await PostsWithKeyAsync("no shop's", AdvanceCalls.PathOf(unplaced), AdvanceBody(), HttpStatusCode.NotFound, NoAdvanceOrder);
                await PostsWithKeyAsync("into the other shop's till", AdvanceCalls.PathOf(own.Orders[0]), AdvanceBody(otherWarehouse), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("own", AdvanceCalls.PathOf(own.Orders[0]), AdvanceBody(), HttpStatusCode.Created);
            },
            ["POST /payments/orders/{orderId:guid}/advances/refunds"] = async () =>
            {
                await PostsWithKeyAsync("other", $"{AdvanceCalls.PathOf(other.Orders[0])}/refunds", AdvanceBody(), HttpStatusCode.NotFound, NoAdvanceOrder);
                await PostsWithKeyAsync(
                    "from the other shop's till", $"{AdvanceCalls.PathOf(own.Orders[0])}/refunds", AdvanceBody(otherWarehouse), HttpStatusCode.Forbidden, OutOfScope);
                await PostsWithKeyAsync("own", $"{AdvanceCalls.PathOf(own.Orders[0])}/refunds", AdvanceBody(), HttpStatusCode.Created);
            },
            ["POST /payments/advance-applications/{id:guid}/reverse"] = async () =>
            {
                await PostsWithKeyAsync(
                    "other", $"/api/payments/advance-applications/{otherUse}/reverse", UndoBody(), HttpStatusCode.NotFound, "payments.advance_not_found");
                await PostsWithKeyAsync("own", $"/api/payments/advance-applications/{ownUse}/reverse", UndoBody(), HttpStatusCode.Created);
            },
            ["POST /payments/advances/{id:guid}/reverse"] = async () =>
            {
                await PostsWithKeyAsync("other", $"/api/payments/advances/{otherAdvance}/reverse", UndoBody(), HttpStatusCode.NotFound, "payments.advance_not_found");

                // Own order, but the money went into the other shop's till.
                var elsewhere = await company.TakenAsync(own.Orders[0], "5.00", "cash", otherWarehouse);
                await PostsWithKeyAsync(
                    "through the other shop's till", $"/api/payments/advances/{elsewhere}/reverse", UndoBody(), HttpStatusCode.Forbidden, OutOfScope);
                var ownAdvance = await company.TakenAsync(own.Orders[0], "5.00", "cash", ownWarehouse);
                await PostsWithKeyAsync("own", $"/api/payments/advances/{ownAdvance}/reverse", UndoBody(), HttpStatusCode.Created);
            },
        };

        Assert.Equal(
            LocationScopeTable.Keys(LocationScopeTable.FilteredSales).Order(StringComparer.Ordinal),
            checks.Keys.Order(StringComparer.Ordinal));
        foreach (var check in checks.Values)
        {
            await check();
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));

        // The refused writes changed nothing in shop B.
        Assert.Equal(other.Orders.Order(), (await IdsAsync(company.Client, $"/api/sales/orders?limit=200")).Intersect(other.Orders).Order());
        Assert.Equal(other.Invoices.Order(), (await IdsAsync(company.Client, $"/api/sales/invoices?warehouseId={otherWarehouse}")).Order());
        var untouched = await company.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{other.Draft}", Ct);
        Assert.Equal("draft", untouched.GetProperty("status").GetString());
        Assert.Equal("5.00", (await company.AdvancesAsync(other.Orders[0])).GetProperty("held").GetString());
        Assert.Equal([other.Payment], await IdsAsync(company.Client, $"/api/payments/payments?invoiceId={other.Posted}"));
        Assert.Equal(
            new[] { other.ReturnedPayment, other.Refund }.Order(),
            (await IdsAsync(company.Client, $"/api/payments/payments?invoiceId={other.Returned}")).Order());
        Assert.Single(_harness.Emails.Messages, mail => mail.To == "buyer@kappa.example");

        // A member limited to no location at all has no documents and cannot make one.
        var idle = await MemberAsync(_harness, company.Client, "Sales");
        await RestrictAsync(_harness, idle.Email);
        Assert.Empty(await IdsAsync(idle.Browser, "/api/sales/orders"));
        Assert.Empty(await IdsAsync(idle.Browser, "/api/sales/invoices"));
        Assert.Empty(await IdsAsync(idle.Browser, "/api/payments/payments"));
        Assert.Empty(await DocumentsAsync(idle.Browser, own.Number));
        await AssertProblemAsync(HttpStatusCode.NotFound, NoInvoice, await idle.Browser.GetAsync($"/api/sales/invoices/{own.Posted}", Ct));
        await AssertProblemAsync(
            HttpStatusCode.Forbidden,
            OutOfScope,
            await BffHarness.PostJsonAsync(idle.Browser, "/api/sales/orders", OrderBody(ownWarehouse, customer, product)));

        // With the member's shop closed, the company's only active till is the other shop's: it is not taken without being named either.
        var closed = await company.PutJsonAsync($"/api/inventory/warehouses/{ownWarehouse}", new { code = "SHOPA", name = "Shop A", isActive = false });
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        await AssertProblemAsync(HttpStatusCode.Forbidden, OutOfScope, await BffHarness.PostJsonAsync(member, "/api/payments/payments", PaymentBody(own.Posted)));
    }

    /// <summary>One shop's documents: a paid invoice with a return and money given back, a posted and paid invoice, two drafts of goods, a draft of a service and three open orders.</summary>
    private async Task<Shop> ShopAsync(SalesHarness company, Guid warehouse, Guid customer, Guid product, Guid service)
    {
        var returned = await company.DraftAsync(customer, warehouse, product, 2m, 20m);
        var sold = await company.PostAndReadAsync(returned);
        var returnedPayment = await CreatedAsync(company.Client, "/api/payments/payments", PaymentBody(returned, amount: sold.GetProperty("gross").GetString()!));
        var note = await CreatedAsync(company.Client, $"/api/sales/invoices/{returned}/credit-notes", CreditBody(sold.GetProperty("lines")[0].GetProperty("id").GetGuid()));
        await company.PostAndReadAsync(note);
        var refunded = await BffHarness.PostJsonAsync(company.Client, "/api/payments/refunds", RefundBody(returned, day: _day), Key());
        Assert.Equal(HttpStatusCode.Created, refunded.StatusCode);
        var refund = (await refunded.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var posted = await company.DraftAsync(customer, warehouse, product, 2m, 20m);
        var read = await company.PostAndReadAsync(posted);
        var paid = await company.PostJsonAsync("/api/payments/payments", PaymentBody(posted));
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        var payment = (await paid.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var draft = await company.DraftAsync(customer, warehouse, product, 1m, 20m);
        var spare = await company.DraftAsync(customer, warehouse, product, 1m, 20m);
        var serviceDraft = await company.DraftAsync(customer, warehouse, service, 1m, 20m);
        List<Guid> orders = [];
        for (var index = 0; index < 3; index++)
        {
            orders.Add(await OrderAsync(company, warehouse, customer, product));
        }

        return new Shop(
            posted,
            read.GetProperty("number").GetString()!,
            read.GetProperty("lines")[0].GetProperty("id").GetGuid(),
            payment,
            returned,
            returnedPayment,
            refund,
            draft,
            serviceDraft,
            [returned, note, posted, draft, spare, serviceDraft],
            orders);
    }

    private async Task<Guid> OrderAsync(SalesHarness company, Guid? warehouse, Guid customer, Guid product) =>
        await CreatedAsync(company.Client, "/api/sales/orders", OrderBody(warehouse, customer, product));

    private static object Line(Guid product) => new { productId = product, quantity = "1", unitPrice = "20", discountPercent = "0" };

    private object OrderBody(Guid? warehouse, Guid customer, Guid product, int? version = null) =>
        new { customerId = customer, orderDate = _day, warehouseId = warehouse, version, lines = new[] { Line(product) } };

    private Dictionary<string, object?> InvoiceBody(Guid? warehouse, Guid customer, object[] lines, int? version = null)
    {
        var body = new Dictionary<string, object?> { ["customerId"] = customer, ["issueDate"] = _day, ["lines"] = lines };

        // Left out rather than null: the field is not nullable on the wire.
        if (warehouse is { } named)
        {
            body["warehouseId"] = named;
        }

        if (version is { } read)
        {
            body["version"] = read;
        }

        return body;
    }

    private object CreditBody(Guid line) => new { issueDate = _day, lines = new[] { new { invoiceLineId = line, quantity = "1" } } };

    private object PaymentBody(Guid invoice, Guid? till = null, string amount = "5.00") =>
        new { invoiceId = invoice, amount, method = "cash", paymentDate = _day, warehouseId = till };

    /// <summary>Money given back: by bank on <paramref name="day"/>, or in cash from a till, which the server dates itself.</summary>
    private static object RefundBody(Guid invoice, Guid? till = null, string? day = null) =>
        new { invoiceId = invoice, amount = "5.00", method = day is null ? "cash" : "bank", refundDate = day, warehouseId = till };

    private object MoveBody(Place from, Place to) => MoneyMoveCalls.TransferBody(from, to, "1.00", _day);

    private object OwnerBody(string method, Guid? till = null) => new { date = _day, direction = "out", method, warehouseId = till, amount = "1.00" };

    private object ExpenseBody(string method, Guid? till = null) =>
        new { date = _day, category = "other", method, amount = "5.00", warehouseId = till };

    private static object ShopExpenseBody(Guid? till = null) => new { category = "utilities", amount = "5.00", warehouseId = till };

    /// <summary>Money taken on an order or given back: the first ignores the reason.</summary>
    private static object AdvanceBody(Guid? till = null) => new { method = "cash", amount = "5.00", reason = "Order cancelled", warehouseId = till };

    private object UndoBody(string? date = null) => new { date = date ?? _day, reason = "Typed twice" };

    private static Dictionary<string, string> Key() => new() { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };

    private static async Task<List<Guid>> IdsAsync(HttpClient browser, string path)
    {
        var listed = await browser.GetFromJsonAsync<JsonElement>(path, Ct);
        return [.. listed.EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];
    }

    private static async Task<List<Guid>> DocumentsAsync(HttpClient browser, string number) =>
        (await SearchAsync(browser, number)).TryGetProperty("documents", out var documents)
            ? [.. documents.EnumerateArray().Select(item => item.GetProperty("id").GetGuid())]
            : [];

    /// <summary>What one shop holds. <see cref="Invoices"/> and <see cref="Orders"/> are in the order they were made.</summary>
    private sealed record Shop(
        Guid Posted,
        string Number,
        Guid PostedLine,
        Guid Payment,
        Guid Returned,
        Guid ReturnedPayment,
        Guid Refund,
        Guid Draft,
        Guid ServiceDraft,
        IReadOnlyList<Guid> Invoices,
        IReadOnlyList<Guid> Orders);
}
