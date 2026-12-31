using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>Files of old debts sent as a browser sends them, and what the answers say.</summary>
internal static class DebtFileCalls
{
    public const string Customers = "/api/payments/opening-debts";

    public const string Suppliers = SupplierPaymentCalls.OpeningDebts;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<HttpResponseMessage> CheckAsync(HttpClient browser, string side, string csv) =>
        SendAsync(browser, side + "/import", Encoding.UTF8.GetBytes(csv));

    public static Task<HttpResponseMessage> LoadAsync(HttpClient browser, string side, string csv, string? key = null) =>
        SendAsync(browser, side + "/import/apply", Encoding.UTF8.GetBytes(csv), key: key ?? Guid.NewGuid().ToString("N"));

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient browser, string path, byte[] file, string type = "text/csv", string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ByteArrayContent(file) };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(browser));
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
        return await browser.SendAsync(request, Ct);
    }

    /// <summary>What a check answers.</summary>
    public static async Task<JsonElement> CheckedAsync(this SalesHarness company, string side, string csv) =>
        await OkAsync(await CheckAsync(company.Client, side, csv));

    /// <summary>What a load answers, once the ledger has handled its debts.</summary>
    public static async Task<JsonElement> LoadedAsync(this SalesHarness company, string side, string csv)
    {
        JsonElement answer = default;
        await company.TrackedAsync(async () => answer = await OkAsync(await LoadAsync(company.Client, side, csv)));
        return answer;
    }

    /// <summary>The rows that keep a file from being loaded, as "row|code"; the check names the same ones.</summary>
    public static async Task<JsonElement> RowsRefusedAsync(this SalesHarness company, string side, string csv, params string[] rows)
    {
        var check = await company.CheckedAsync(side, csv);
        Assert.Equal(rows, Faults(check));
        using var response = await LoadAsync(company.Client, side, csv);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.UnprocessableEntity, $"{(int)response.StatusCode} {body}");
        var problem = BffHarness.Json(body);
        Assert.Equal("metadata.import_rows_invalid", problem.GetProperty("code").GetString());
        Assert.Equal(rows, Faults(problem));
        return check;
    }

    public static string Counts(JsonElement answer) =>
        string.Join(' ', answer.GetProperty("counts").EnumerateObject().Select(count => $"{count.Name}={count.Value}"));

    /// <summary>The errors of one row of a check.</summary>
    public static JsonElement[] ErrorsOf(JsonElement answer, int row) =>
        [.. Rows(answer).Single(item => item.GetProperty("row").GetInt32() == row).GetProperty("errors").EnumerateArray()];

    public static IEnumerable<JsonElement> Rows(JsonElement answer) => answer.GetProperty("rows").EnumerateArray();

    /// <summary>A Polish tax ID with a right check digit; the first of them from the seed on.</summary>
    public static string TaxId(int seed)
    {
        int[] weights = [6, 5, 7, 2, 3, 4, 5, 6, 7];
        for (var number = 500_000_000 + (seed * 10); ; number++)
        {
            var digits = number.ToString(CultureInfo.InvariantCulture);
            var check = digits.Zip(weights, (digit, weight) => (digit - '0') * weight).Sum() % 11;
            if (check < 10)
            {
                return digits + check.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    private static List<string> Faults(JsonElement answer) =>
    [
        .. Rows(answer).SelectMany(row => row.GetProperty("errors").EnumerateArray()
            .Select(error => $"{row.GetProperty("row").GetInt32()}|{error.GetProperty("code").GetString()}")),
    ];

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        }
    }
}
