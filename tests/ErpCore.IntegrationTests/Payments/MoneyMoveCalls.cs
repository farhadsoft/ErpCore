using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>One end of a transfer in a test: a till, the cash of no shop, or the bank.</summary>
internal sealed record Place(string Method, Guid? Shop = null, bool NoShop = false)
{
    public static readonly Place Bank = new("bank");

    public static readonly Place Nowhere = new("cash", NoShop: true);

    public static Place Till(Guid? shop = null) => new("cash", shop);
}

/// <summary>The routes of transfers and of the owner's money, each call with a key of its own.</summary>
internal static class MoneyMoveCalls
{
    public const string Transfers = "/api/payments/transfers";

    public const string OwnerMoney = "/api/payments/owner-money";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Gives a Polish company the account of the owner's money, which its chart leaves to the accountant.</summary>
    public static async Task MapOwnerMoneyAsync(this SalesHarness company)
    {
        var account = await company.PostJsonAsync(
            "/api/ledger/accounts", new { code = "898", name = "Owner's money", type = "equity", parentCode = (string?)null });
        Assert.True(account.StatusCode == HttpStatusCode.Created, await account.Content.ReadAsStringAsync(Ct));
        var mapped = await company.PutJsonAsync("/api/ledger/roles/owner_money", new { accountCode = "898" });
        Assert.True(mapped.StatusCode == HttpStatusCode.OK, await mapped.Content.ReadAsStringAsync(Ct));
    }

    public static Task<HttpResponseMessage> TransferAsync(
        this SalesHarness company, Place from, Place to, string? amount = "10.00", string? date = null, string? comment = null) =>
        SendAsync(company.Client, Transfers, TransferBody(from, to, amount, date ?? company.Today, comment));

    public static object TransferBody(Place from, Place to, string? amount, string? date, string? comment = null) => new
    {
        date,
        fromMethod = from.Method,
        fromWarehouseId = from.Shop,
        fromNoShop = from.NoShop,
        toMethod = to.Method,
        toWarehouseId = to.Shop,
        amount,
        comment,
    };

    public static Task<HttpResponseMessage> OwnerAsync(
        this SalesHarness company, string? direction, string? amount = "10.00", string? method = "cash", Guid? shop = null, string? date = null) =>
        SendAsync(company.Client, OwnerMoney, new { date = date ?? company.Today, direction, method, warehouseId = shop, amount });

    /// <summary>The id of a transfer, once the ledger has handled it.</summary>
    public static Task<Guid> MovedAsync(this SalesHarness company, Place from, Place to, string amount = "10.00", string? date = null) =>
        BookedAsync(company, () => company.TransferAsync(from, to, amount, date));

    /// <summary>The id of a record of the owner's money, once the ledger has handled it.</summary>
    public static Task<Guid> OwnerMovedAsync(
        this SalesHarness company, string direction, string amount = "10.00", string method = "cash", Guid? shop = null, string? date = null) =>
        BookedAsync(company, () => company.OwnerAsync(direction, amount, method, shop, date));

    public static Task<HttpResponseMessage> UndoMoveAsync(this SalesHarness company, string path, Guid row, string? date = null) =>
        SendAsync(company.Client, $"{path}/{row}/reverse", new { date = date ?? company.Today, reason = "Typed twice" });

    /// <summary>The id of an undo, once the ledger has handled it.</summary>
    public static Task<Guid> MoveUndoneAsync(this SalesHarness company, string path, Guid row, string? date = null) =>
        BookedAsync(company, () => company.UndoMoveAsync(path, row, date));

    /// <summary>The id of the row a call made, once the ledger has handled it.</summary>
    public static async Task<Guid> BookedAsync(SalesHarness company, Func<Task<HttpResponseMessage>> call)
    {
        JsonElement row = default;
        await company.TrackedAsync(async () => row = await CreatedAsync(call()));
        return row.GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient browser, string path, object body) =>
        BffHarness.PostJsonAsync(browser, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });
}
