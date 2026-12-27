using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>Buying from a supplier, what is owed for it and paying it, each call with a key of its own.</summary>
internal static class SupplierPaymentCalls
{
    public const string Payables = "/api/payments/payables";

    public const string SupplierPayments = "/api/payments/supplier-payments";

    public const string OpeningDebts = "/api/payments/supplier-opening-debts";

    private static readonly string[] DebtColumns = ["kind", "amount", "paid", "owed"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<Guid> SupplierAsync(this SalesHarness company, string name = "Alfa MMC") => company.PartyAsync("supplier", name);

    public static async Task<Guid> PartyAsync(this SalesHarness company, string entity, string name)
    {
        var data = new Dictionary<string, object?> { ["name"] = name, ["kind"] = "legal", ["country"] = "PL" };
        return (await CreatedAsync(company.PostJsonAsync($"/api/metadata/records/{entity}", new { data }))).GetProperty("id").GetGuid();
    }

    /// <summary>The document of one piece received for <paramref name="total"/>, once the ledger has handled it.</summary>
    public static async Task<Guid> BoughtAsync(
        this SalesHarness company, Guid shop, Guid product, Guid? supplier, string total, string? date = null)
    {
        JsonElement document = default;
        await company.TrackedAsync(async () => document = await CreatedAsync(company.PostJsonAsync(
            "/api/inventory/receipts",
            new
            {
                warehouseId = shop,
                documentDate = date ?? company.Today,
                supplierId = supplier,
                lines = new[] { new { productId = product, quantity = "1", unitCost = total } },
            })));
        return document.GetProperty("documentId").GetGuid();
    }

    public static object PaymentBody(
        Guid supplier,
        string? amount,
        string? owed,
        string? date,
        string? method = "bank",
        Guid? shop = null,
        Guid? employee = null,
        string? comment = null) => new { supplierId = supplier, date, method, amount, owed, warehouseId = shop, employeeId = employee, comment };

    public static Task<HttpResponseMessage> PaySupplierAsync(
        this SalesHarness company, Guid supplier, string? amount, string? owed, string? method = "bank", Guid? shop = null, string? date = null) =>
        SendAsync(company.Client, SupplierPayments, PaymentBody(supplier, amount, owed, date ?? company.Today, method, shop));

    /// <summary>The id of a payment to a supplier, once the ledger has handled it.</summary>
    public static Task<Guid> PaidSupplierAsync(
        this SalesHarness company, Guid supplier, string amount, string owed, string method = "bank", Guid? shop = null, string? date = null) =>
        MoneyMoveCalls.BookedAsync(company, () => company.PaySupplierAsync(supplier, amount, owed, method, shop, date));

    public static object OpeningDebtsBody(params (Guid Supplier, string? Amount)[] lines) =>
        new { lines = lines.Select(line => new { supplierId = line.Supplier, amount = line.Amount }) };

    public static Task<HttpResponseMessage> OweAsync(this SalesHarness company, params (Guid Supplier, string? Amount)[] lines) =>
        SendAsync(company.Client, OpeningDebts, OpeningDebtsBody(lines));

    /// <summary>The id of one supplier's opening debt, once the ledger has handled it.</summary>
    public static async Task<Guid> OwedBeforeAsync(this SalesHarness company, Guid supplier, string amount)
    {
        JsonElement saved = default;
        await company.TrackedAsync(async () => saved = await CreatedAsync(company.OweAsync((supplier, amount))));
        return Assert.Single(saved.GetProperty("rows").EnumerateArray()).GetProperty("id").GetGuid();
    }

    public static Task<HttpResponseMessage> UndoOwedAsync(this SalesHarness company, Guid debt, string? reason = "Typed wrong") =>
        SendAsync(company.Client, $"{OpeningDebts}/{debt}/reverse", new { reason });

    /// <summary>The id of the row that took an opening debt back, once the ledger has handled it.</summary>
    public static Task<Guid> OwedUndoneAsync(this SalesHarness company, Guid debt) =>
        MoneyMoveCalls.BookedAsync(company, () => company.UndoOwedAsync(debt));

    /// <summary>What one supplier is owed for: the debt, then per open debt its kind, amount, paid and owed.</summary>
    public static async Task<string[]> DebtAsync(this SalesHarness company, Guid supplier)
    {
        var details = await company.Client.GetFromJsonAsync<JsonElement>($"{Payables}/{supplier}", Ct);
        return
        [
            details.GetProperty("owed").GetString()!,
            .. details.GetProperty("debts").EnumerateArray()
                .Select(debt => string.Join(' ', DebtColumns.Select(name => debt.GetProperty(name).GetString()))),
        ];
    }

    /// <summary>What the list of debts adds up to is what the books hold on the suppliers' account.</summary>
    public static async Task AssertOwedAsBookedAsync(this SalesHarness company, string total)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(company.Handler.OwnerConnectionString, Ct);
        var booked = await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT sum(l.credit - l.debit)::numeric(18,2)::text
               FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
               JOIN ledger.account_roles r ON r.tenant_id = e.tenant_id AND r.account_code = l.account_code AND r.role = 'grni'
              WHERE e.tenant_id = '{company.Tenant.Value}'
             """,
            Ct);
        var listed = await company.Client.GetFromJsonAsync<JsonElement>(Payables, Ct);
        Assert.Equal((total, total), (listed.GetProperty("total").GetString(), Assert.Single(booked)));
    }

    public static Task<HttpResponseMessage> SendAsync(HttpClient browser, string path, object body) =>
        BffHarness.PostJsonAsync(browser, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });

    /// <summary>The refusal's body, after its status and code were checked.</summary>
    public static async Task<JsonElement> ProblemAsync(Task<HttpResponseMessage> call, HttpStatusCode status, string code)
    {
        var response = await call;
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal((status, code), (response.StatusCode, problem.GetProperty("code").GetString()));
        return problem;
    }
}
