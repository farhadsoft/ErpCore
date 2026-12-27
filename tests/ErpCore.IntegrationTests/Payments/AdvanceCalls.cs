using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Sales.Contracts;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>The routes of money taken on a customer order, as a company's administrator or a member calls them, each call with a key of its own.</summary>
internal static class AdvanceCalls
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string PathOf(Guid order) => $"/api/payments/orders/{order}/advances";

    /// <summary>Gives a Polish company the account of customer advances, which its chart leaves to the accountant.</summary>
    public static async Task MapAdvancesAsync(this SalesHarness company)
    {
        var account = await company.PostJsonAsync(
            "/api/ledger/accounts", new { code = "845", name = "Customer advances", type = "liability", parentCode = (string?)null });
        Assert.True(account.StatusCode == HttpStatusCode.Created, await account.Content.ReadAsStringAsync(Ct));
        var mapped = await company.PutJsonAsync("/api/ledger/roles/customer_advances", new { accountCode = "845" });
        Assert.True(mapped.StatusCode == HttpStatusCode.OK, await mapped.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>The company pays no VAT from <paramref name="from"/>: only then may money be taken in advance.</summary>
    public static Task StopVatAsync(this SalesHarness company, string from) => company.VatStatusAsync(from, isPayer: false);

    public static async Task VatStatusAsync(this SalesHarness company, string from, bool isPayer)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(company.Handler.OwnerConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner,
            $"""
             INSERT INTO sales.vat_statuses (id, tenant_id, effective_from, is_vat_payer, recorded_at, recorded_by)
             VALUES ('{Guid.CreateVersion7()}', '{company.Tenant.Value}', '{from}', {isPayer}, now(), NULL)
             """,
            Ct));
    }

    /// <summary>A customer order of one product, dated today unless a date is given.</summary>
    public static async Task<Guid> AdvanceOrderAsync(
        this SalesHarness company,
        Guid customer,
        Guid? warehouse,
        Guid product,
        string quantity = "1",
        string unitPrice = "20.00",
        string? date = null) =>
        (await RefundCompany.CreatedAsync(company.PostJsonAsync("/api/sales/orders", new
        {
            customerId = customer,
            orderDate = date ?? company.Today,
            warehouseId = warehouse,
            lines = new[] { new { productId = product, quantity, unitPrice, discountPercent = "0" } },
        }))).GetProperty("id").GetGuid();

    public static Task<HttpResponseMessage> TakeAsync(
        HttpClient browser, Guid order, string amount, string method = "bank", string? date = null, Guid? till = null) =>
        SendAsync(browser, PathOf(order), new { method, amount, date, warehouseId = till });

    public static Task<HttpResponseMessage> TakeAsync(
        this SalesHarness company, Guid order, string amount, string method = "bank", string? date = null, Guid? till = null) =>
        TakeAsync(company.Client, order, amount, method, date, till);

    /// <summary>The id of money taken.</summary>
    public static async Task<Guid> TakenAsync(this SalesHarness company, Guid order, string amount, string method = "bank", Guid? till = null) =>
        (await RefundCompany.CreatedAsync(company.TakeAsync(order, amount, method, till: till))).GetProperty("id").GetGuid();

    public static Task<HttpResponseMessage> GiveBackAsync(
        this SalesHarness company, Guid order, string amount, string method = "bank", string? reason = "Order cancelled", Guid? till = null) =>
        GiveBackAsync(company.Client, order, amount, method, reason, till);

    public static Task<HttpResponseMessage> GiveBackAsync(
        HttpClient browser, Guid order, string amount, string method, string? reason = "Order cancelled", Guid? till = null) =>
        SendAsync(browser, $"{PathOf(order)}/refunds", new { method, amount, reason, warehouseId = till });

    /// <summary>The id of money given back.</summary>
    public static async Task<Guid> GivenBackAsync(this SalesHarness company, Guid order, string amount, string method = "bank") =>
        (await RefundCompany.CreatedAsync(company.GiveBackAsync(order, amount, method))).GetProperty("id").GetGuid();

    public static Task<HttpResponseMessage> UndoAdvanceAsync(this SalesHarness company, Guid row, string? reason = "Typed twice") =>
        UndoAdvanceAsync(company.Client, row, reason);

    public static Task<HttpResponseMessage> UndoAdvanceAsync(HttpClient browser, Guid row, string? reason = "Typed twice") =>
        SendAsync(browser, $"/api/payments/advances/{row}/reverse", new { reason });

    /// <summary>The order's money: held, what may still be taken, and the rows.</summary>
    public static async Task<JsonElement> AdvancesAsync(this SalesHarness company, Guid order)
    {
        var response = await company.Client.GetAsync(PathOf(order), Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    public static Task<HttpResponseMessage> TakeBackAsync(this SalesHarness company, Guid application, string? reason = "Wrong order") =>
        TakeBackAsync(company.Client, application, reason);

    /// <summary>Takes what an invoice used back to its order.</summary>
    public static Task<HttpResponseMessage> TakeBackAsync(HttpClient browser, Guid application, string? reason = "Wrong order") =>
        SendAsync(browser, $"/api/payments/advance-applications/{application}/reverse", new { reason });

    /// <summary>A draft invoice made from one line of the order, in the order's shop.</summary>
    public static async Task<HttpResponseMessage> SellAsync(
        this SalesHarness company, HttpClient browser, Guid order, string quantity, string? unitPrice = null, int line = 0, string? date = null)
    {
        var read = await company.Client.GetFromJsonAsync<JsonElement>($"/api/sales/orders/{order}", Ct);
        var sold = new Dictionary<string, object>
        {
            ["orderLineId"] = read.GetProperty("lines")[line].GetProperty("id").GetGuid(),
            ["quantity"] = quantity,
        };
        if (unitPrice is not null)
        {
            sold["unitPrice"] = unitPrice;
        }

        return await BffHarness.PostJsonAsync(
            browser,
            $"/api/sales/orders/{order}/invoice",
            new { issueDate = date ?? company.Today, warehouseId = read.GetProperty("warehouseId").GetGuid(), lines = new[] { sold } });
    }

    /// <summary>The id of such a draft.</summary>
    public static async Task<Guid> SoldAsync(
        this SalesHarness company, Guid order, string quantity, string? unitPrice = null, string? date = null) =>
        (await RefundCompany.CreatedAsync(company.SellAsync(company.Client, order, quantity, unitPrice, date: date))).GetProperty("id").GetGuid();

    /// <summary>The whole of a one-line order sold and posted, so that the invoice uses what is held; the invoice and the row of the use.</summary>
    public static async Task<(Guid Invoice, Guid Application)> UsedAsync(this SalesHarness company, Guid order, string quantity, string? date = null)
    {
        var invoice = await company.SoldAsync(order, quantity, date: date);
        await company.TrackedAsync(() => company.PostAndReadAsync(invoice));
        var used = Assert.Single(
            (await company.AdvancesAsync(order)).GetProperty("applications").EnumerateArray(),
            row => row.GetProperty("invoiceId").GetGuid() == invoice);
        return (invoice, used.GetProperty("id").GetGuid());
    }

    /// <summary>Sends requests that all wait for the order's lock, each behind the one before it, and then lets them go.</summary>
    public static async Task<HttpResponseMessage[]> QueuedAsync(this SalesHarness company, Guid order, params Func<Task<HttpResponseMessage>>[] requests)
    {
        List<Task<HttpResponseMessage>> sent = [];
        var key = $"hashtext('{OrderLock.Key(order)}')";
        await using (var holder = await TestDatabase.OpenOwnerConnectionAsync(company.Handler.OwnerConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(holder, $"SELECT pg_advisory_lock({key})", Ct);
            foreach (var request in requests)
            {
                sent.Add(request());
                var waiting = await Eventually.UntilAsync(
                    token => TestDatabase.CountAsync(
                        holder,
                        $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND objsubid = 1 AND objid = {key}::oid AND NOT granted AND {TestDatabase.InThisDatabase}",
                        token),
                    count => count >= sent.Count || sent[^1].IsCompleted,
                    "the request waiting for the order's lock",
                    Ct);
                Assert.True(waiting >= sent.Count, $"Request {sent.Count} did not take the order's lock.");
            }

            await TestDatabase.ExecuteAsync(holder, $"SELECT pg_advisory_unlock({key})", Ct);
        }

        return await Task.WhenAll(sent);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient browser, string path, object body) =>
        BffHarness.PostJsonAsync(browser, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });
}
