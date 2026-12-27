using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>The routes of the tills and of the money a company starts with, as its administrator or a member calls them.</summary>
internal static class TillCalls
{
    public const string Openings = "/api/payments/openings";

    public const string StartDate = Openings + "/start-date";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Gives a Polish company the account of opening balances, which its chart leaves to the accountant.</summary>
    public static async Task MapOpeningsAsync(this SalesHarness company)
    {
        var account = await company.PostJsonAsync(
            "/api/ledger/accounts", new { code = "899", name = "Opening balances", type = "equity", parentCode = (string?)null });
        Assert.True(account.StatusCode == HttpStatusCode.Created, await account.Content.ReadAsStringAsync(Ct));
        var mapped = await company.PutJsonAsync("/api/ledger/roles/opening_balance", new { accountCode = "899" });
        Assert.True(mapped.StatusCode == HttpStatusCode.OK, await mapped.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>
    /// Takes a role's mapping away as the table owner: the account stays, so the ledger does not map it again and refuses what needs
    /// the role until somebody chooses an account.
    /// </summary>
    public static async Task UnmapAsync(this SalesHarness company, string role)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(company.Handler.OwnerConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                owner, $"DELETE FROM ledger.account_roles WHERE tenant_id = '{company.Tenant.Value}' AND role = '{role}'", Ct));
    }

    public static Task<HttpResponseMessage> StartAsync(this SalesHarness company, DateOnly date) =>
        company.PutJsonAsync(StartDate, new { date = Text(date) });

    /// <summary>Sets the company's start date and fails the test when it was refused.</summary>
    public static async Task StartedAsync(this SalesHarness company, DateOnly date)
    {
        var response = await company.StartAsync(date);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    public static Task<HttpResponseMessage> OpeningAsync(
        HttpClient browser, string amount, string method = "cash", Guid? shop = null, DateOnly? date = null) =>
        SendAsync(browser, Openings, new { method, amount, warehouseId = shop, date = date is { } day ? Text(day) : null });

    public static Task<HttpResponseMessage> OpeningAsync(
        this SalesHarness company, string amount, string method = "cash", Guid? shop = null, DateOnly? date = null) =>
        OpeningAsync(company.Client, amount, method, shop, date);

    /// <summary>The id of an opening figure, once the ledger has handled it.</summary>
    public static async Task<Guid> OpenedAsync(
        this SalesHarness company, string amount, string method = "cash", Guid? shop = null, DateOnly? date = null)
    {
        JsonElement row = default;
        await company.TrackedAsync(async () => row = await CreatedAsync(company.OpeningAsync(amount, method, shop, date)));
        return row.GetProperty("id").GetGuid();
    }

    public static Task<HttpResponseMessage> UndoOpeningAsync(HttpClient browser, Guid opening) =>
        SendAsync(browser, $"{Openings}/{opening}/reverse", new { reason = "Typed wrong" });

    /// <summary>The row that took an opening figure back, once the ledger has handled it.</summary>
    public static async Task<JsonElement> OpeningUndoneAsync(this SalesHarness company, Guid opening)
    {
        JsonElement row = default;
        await company.TrackedAsync(async () => row = await CreatedAsync(UndoOpeningAsync(company.Client, opening)));
        return row;
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient browser, string path, object body) =>
        BffHarness.PostJsonAsync(browser, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });
}
