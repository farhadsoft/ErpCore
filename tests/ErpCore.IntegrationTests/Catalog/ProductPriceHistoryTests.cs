using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>Every price a product was given, by documents and on its card (decision 172), and the document that came after a posted one.</summary>
public sealed class ProductPriceHistoryTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private PriceDocumentApi _api = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _api = await PriceDocumentApi.OpenAsync(postgres, host, "price-history");

    public ValueTask DisposeAsync()
    {
        _api.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task The_history_keeps_every_document_and_card_price_newest_first_and_marks_the_one_in_force()
    {
        var today = _api.Today;
        var (product, _) = await _api.ProductAsync();
        var (other, _) = await _api.ProductAsync();
        await _api.CardAsync(_api.Sales, product, "5", today);
        await _api.CardAsync(_api.Sales, other, "99", today);
        var undone = await PostedAsync(today, (product, [(_api.Sales, "7")]));
        await _api.UnpostAsync(undone.Id);
        Tick();
        await _api.CardAsync(_api.Sales, product, "6", today);
        Tick();
        var both = await PostedAsync(today, (product, [(_api.Sales, "8"), (_api.Wholesale, "6.5")]));
        var future = await PostedAsync(today.AddDays(10), (product, [(_api.Sales, "9")]));

        // None of these gave the product a price: a draft, an empty box and a switched-off zero.
        await _api.DraftAsync(today.AddDays(11), [(product, [(_api.Sales, "1")])]);
        await PostedAsync(today.AddDays(12), (product, [(_api.Sales, "0"), (_api.Wholesale, null)]), (other, [(_api.Sales, "2")]));

        // A price of before this history has no time and no person: the last of its day.
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO catalog.product_card_prices (id, tenant_id, price_list_id, product_id, valid_from, unit_price) VALUES (gen_random_uuid(), '{_api.Company.Tenant.Value}', '{_api.Sales}', '{product}', '{today:yyyy-MM-dd}', 4)",
                Ct);
        }

        var history = await HistoryAsync(_api.Admin, product);
        Assert.Equal(6, history.GetProperty("total").GetInt32());
        Assert.Equal(
            [
                $"document {future.Number} posted {today.AddDays(10):yyyy-MM-dd} Sales 9",
                $"document {both.Number} posted {today:yyyy-MM-dd} Sales 8*, Wholesale 6.5*",
                $"card   {today:yyyy-MM-dd} Sales 6",
                $"document {undone.Number} unposted {today:yyyy-MM-dd} Sales 7",
                $"card   {today:yyyy-MM-dd} Sales 5",
                $"card   {today:yyyy-MM-dd} Sales 4",
            ],
            Rows(history));
        var rows = history.GetProperty("rows").EnumerateArray().ToList();
        Assert.All(rows.Take(5), row => Assert.Equal((JsonValueKind.String, JsonValueKind.String), (row.GetProperty("setAt").ValueKind, row.GetProperty("setBy").ValueKind)));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (rows[5].GetProperty("setAt").ValueKind, rows[5].GetProperty("setBy").ValueKind));
        Assert.Equal(both.Id, rows[1].GetProperty("documentId").GetGuid());

        // The document undone, the card's last price counts again.
        await _api.UnpostAsync(both.Id);
        Assert.Contains($"card   {today:yyyy-MM-dd} Sales 6*", Rows(await HistoryAsync(_api.Admin, product)));

        var page = await HistoryAsync(_api.Admin, product, "?offset=1&limit=2");
        Assert.Equal(6, page.GetProperty("total").GetInt32());
        Assert.Equal(Rows(await HistoryAsync(_api.Admin, product)).Skip(1).Take(2), Rows(page));
    }

    [Theory]
    [InlineData("?limit=0", "/limit")]
    [InlineData("?limit=201", "/limit")]
    [InlineData("?offset=-1", "/offset")]
    public async Task A_page_outside_the_range_is_refused_with_its_path(string query, string path)
    {
        var (product, _) = await _api.ProductAsync();
        var refused = await _api.Admin.GetAsync($"/api/catalog/products/{product}/price-history{query}", Ct);
        var body = await PriceDocumentApi.RefusedAsync(refused, HttpStatusCode.UnprocessableEntity, "catalog.price_setting.invalid");
        Assert.True(body.GetProperty("errors").TryGetProperty(path, out _));
    }

    [Fact]
    public async Task Without_the_cost_right_the_cost_prices_are_gone_and_another_company_finds_no_product()
    {
        var today = _api.Today;
        var (product, _) = await _api.ProductAsync();
        await PostedAsync(today, (product, [(_api.Cost, "3.1234"), (_api.Sales, "8")]));
        await PostedAsync(today.AddDays(1), (product, [(_api.Cost, "3.4321")]));
        Assert.Equal(2, (await HistoryAsync(_api.Admin, product)).GetProperty("total").GetInt32());

        using var without = await _api.MemberWithAsync("catalog.read");
        var seen = await HistoryAsync(without, product);
        Assert.Equal(1, seen.GetProperty("total").GetInt32());
        Assert.DoesNotContain("3.1234", seen.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(_api.Cost.ToString(), seen.GetRawText(), StringComparison.Ordinal);

        using var stranger = (await host.OpenCompanyAsync("price-history-other")).Browser;
        await PriceDocumentApi.RefusedAsync(await stranger.GetAsync($"/api/catalog/products/{product}/price-history", Ct), HttpStatusCode.NotFound, "catalog.not_found");
    }

    [Fact]
    public async Task A_posted_document_names_the_first_later_document_with_a_price_of_the_same_product_in_the_same_list()
    {
        var today = _api.Today;
        var (product, _) = await _api.ProductAsync();
        var (other, _) = await _api.ProductAsync();
        // The next two have a product and a list of the first one, but never the two together.
        var first = await PostedAsync(today.AddDays(1), (product, [(_api.Sales, "1"), (_api.Cost, "0.5")]), (other, [(_api.Wholesale, "1")]));
        await PostedAsync(today.AddDays(2), (other, [(_api.Sales, "2")]));
        await PostedAsync(today.AddDays(2), (product, [(_api.Wholesale, "2")]));
        var cost = await PostedAsync(today.AddDays(3), (product, [(_api.Cost, "0.6")]));
        var second = await PostedAsync(today.AddDays(4), (product, [(_api.Sales, "3")]));
        await PostedAsync(today.AddDays(5), (product, [(_api.Sales, "4")]));

        Assert.Equal(cost.Number, await NextAsync(_api.Admin, first.Id));

        // The link itself would tell that a cost price was set.
        using var without = await _api.MemberWithAsync("catalog.read");
        Assert.Equal(second.Number, await NextAsync(without, first.Id));
        Assert.Null(await NextAsync(_api.Admin, cost.Id));

        await _api.UnpostAsync(cost.Id);
        Assert.Equal(second.Number, await NextAsync(_api.Admin, first.Id));
        Assert.Null(await NextAsync(_api.Admin, cost.Id));
        Assert.Null(await NextAsync(_api.Admin, await _api.DraftAsync(today, [(product, [(_api.Sales, "1")])])));
    }

    private async Task<(Guid Id, string Number)> PostedAsync(DateOnly date, params (Guid Product, (Guid List, string? Price)[] Prices)[] rows)
    {
        // The test clock stands still; the order of the documents is the order of their posts.
        Tick();
        var id = await _api.DraftAsync(date, rows);
        return (id, (await _api.PostAsync(id)).GetProperty("number").GetString()!);
    }

    private void Tick() => host.Harness.Clock.Advance(TimeSpan.FromSeconds(1));

    private static async Task<string?> NextAsync(HttpClient client, Guid id)
    {
        var next = (await PriceDocumentApi.ReadAsync(client, $"{PriceDocumentApi.Documents}/{id}")).GetProperty("next");
        return next.ValueKind == JsonValueKind.Null ? null : next.GetProperty("number").GetString();
    }

    private static Task<JsonElement> HistoryAsync(HttpClient client, Guid product, string query = "") =>
        PriceDocumentApi.ReadAsync(client, $"/api/catalog/products/{product}/price-history{query}");

    private List<string> Rows(JsonElement history) =>
        [.. history.GetProperty("rows").EnumerateArray().Select(row =>
            $"{row.GetProperty("kind").GetString()} {row.GetProperty("number").GetString()} {row.GetProperty("status").GetString()} {row.GetProperty("validFrom").GetString()} "
            + string.Join(", ", row.GetProperty("prices").EnumerateArray()
                .Select(price => $"{(price.GetProperty("priceListId").GetGuid() == _api.Sales ? "Sales" : "Wholesale")} {price.GetProperty("price").GetString()}{(price.GetProperty("inForce").GetBoolean() ? "*" : string.Empty)}")
                .Order(StringComparer.Ordinal)))];
}
