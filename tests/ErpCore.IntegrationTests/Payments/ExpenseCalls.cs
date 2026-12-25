using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>The expense routes as a company's administrator or a member calls them, each call with a key of its own unless one is given.</summary>
internal static class ExpenseCalls
{
    public const string Path = "/api/payments/expenses";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Gives a Polish company the accounts of expenses, which its chart leaves to the accountant: 402 for transport and 403 for the rest.
    /// Without them the ledger refuses an expense, and an expense that is not in the books cannot be undone.
    /// </summary>
    public static async Task MapExpensesAsync(this SalesHarness company)
    {
        foreach (var (role, code) in new[] { ("expense_transport", "402"), ("expense_other", "403") })
        {
            var account = await company.PostJsonAsync(
                "/api/ledger/accounts", new { code, name = $"Costs {code}", type = "expense", parentCode = (string?)null });
            Assert.True(account.StatusCode == HttpStatusCode.Created, await account.Content.ReadAsStringAsync(Ct));
            var mapped = await company.PutJsonAsync($"/api/ledger/roles/{role}", new { accountCode = code });
            Assert.True(mapped.StatusCode == HttpStatusCode.OK, await mapped.Content.ReadAsStringAsync(Ct));
        }
    }

    public static Task<HttpResponseMessage> ExpenseAsync(
        HttpClient browser,
        string date,
        string? amount = "10.00",
        string? category = "other",
        string? method = "cash",
        Guid? shop = null,
        Guid? employee = null,
        string? comment = null,
        string? key = null) =>
        BffHarness.PostJsonAsync(
            browser,
            Path,
            new { date, category, method, amount, warehouseId = shop, employeeId = employee, comment },
            Key(key));

    public static Task<HttpResponseMessage> ExpenseAsync(
        this SalesHarness company,
        string date,
        string? amount = "10.00",
        string? category = "other",
        string? method = "cash",
        Guid? shop = null,
        Guid? employee = null,
        string? comment = null,
        string? key = null) =>
        ExpenseAsync(company.Client, date, amount, category, method, shop, employee, comment, key);

    /// <summary>The created row of an expense.</summary>
    public static Task<JsonElement> CreatedExpenseAsync(
        this SalesHarness company,
        string date,
        string amount = "10.00",
        string category = "other",
        string method = "cash",
        Guid? shop = null,
        string? comment = null) =>
        RefundCompany.CreatedAsync(company.ExpenseAsync(date, amount, category, method, shop, comment: comment));

    /// <summary>The id of an expense, once the ledger has handled it.</summary>
    public static async Task<Guid> SpentAsync(
        this SalesHarness company,
        string date,
        string amount = "10.00",
        string category = "other",
        string method = "cash",
        Guid? shop = null)
    {
        var expense = Guid.Empty;
        await company.TrackedAsync(async () =>
            expense = (await company.CreatedExpenseAsync(date, amount, category, method, shop)).GetProperty("id").GetGuid());
        return expense;
    }

    public static Task<HttpResponseMessage> UndoExpenseAsync(
        HttpClient browser,
        Guid expense,
        string date,
        string? reason = "Typed twice",
        string? key = null) =>
        BffHarness.PostJsonAsync(browser, $"{Path}/{expense}/reverse", new { date, reason }, Key(key));

    public static Task<HttpResponseMessage> UndoExpenseAsync(
        this SalesHarness company,
        Guid expense,
        string date,
        string? reason = "Typed twice",
        string? key = null) =>
        UndoExpenseAsync(company.Client, expense, date, reason, key);

    /// <summary>Adds an article of the company's own and returns its code.</summary>
    public static async Task<string> AddArticleAsync(this SalesHarness company, string name, bool forShops) =>
        (await RefundCompany.CreatedAsync(company.PostJsonAsync("/api/payments/expense-articles", new { name, forShops }))).GetProperty("code").GetString()!;

    /// <summary>Opens one of the five articles for the shops.</summary>
    public static Task OpenForShopsAsync(this SalesHarness company, string code, bool active = true) =>
        ChangeBuiltInAsync(company, code, active, forShops: true);

    /// <summary>Closes one of the five articles for the shops, and retires it when asked.</summary>
    public static Task CloseForShopsAsync(this SalesHarness company, string code, bool active = true) =>
        ChangeBuiltInAsync(company, code, active, forShops: false);

    private static async Task ChangeBuiltInAsync(SalesHarness company, string code, bool active, bool forShops)
    {
        var list = await company.Client.GetFromJsonAsync<JsonElement>("/api/payments/expense-articles", Ct);
        var article = list.GetProperty("rows").EnumerateArray().Single(row => row.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
        var response = await company.PutJsonAsync($"/api/payments/expense-articles/{article}", new { active, forShops });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>The list with its totals.</summary>
    public static async Task<JsonElement> ExpensesAsync(this SalesHarness company, string query = "")
    {
        var response = await company.Client.GetAsync(Path + query, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static Dictionary<string, string> Key(string? key) => new() { ["Idempotency-Key"] = key ?? Guid.NewGuid().ToString("N") };
}
