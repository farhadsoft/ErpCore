using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// What stops a price document and a price on the product card (decisions 171, 173 and 174): a price another posted document has set for
/// the same list, product and day is not replaced, every fault comes at once with what is needed to fix it, and the check before a post
/// tells the same faults and the two warnings.
/// </summary>
public sealed class PriceDocumentFaultTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string AlreadySet = "catalog.price_setting.already_set";

    private PriceDocumentApi _api = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _api = await PriceDocumentApi.OpenAsync(postgres, host, "price-faults");

    public ValueTask DisposeAsync()
    {
        _api.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_post_over_another_documents_prices_names_every_clash_writes_nothing_and_burns_no_number()
    {
        var date = _api.Today.AddDays(3);
        var (whole, wholeCode) = await _api.ProductAsync();
        var (part, partCode) = await _api.ProductAsync();
        var (free, _) = await _api.ProductAsync();
        var first = await _api.DraftAsync(date, [(whole, [(_api.Sales, "10"), (_api.Wholesale, "8")]), (part, [(_api.Sales, "20")])]);
        var number = (await _api.PostAsync(first)).GetProperty("number").GetString()!;

        var second = await _api.DraftAsync(date, [
            (free, [(_api.Sales, "1"), (_api.Wholesale, "1")]),
            (whole, [(_api.Sales, "11"), (_api.Wholesale, "9")]),
            (part, [(_api.Sales, "21"), (_api.Wholesale, "19")])]);
        var body = await PriceDocumentApi.RefusedAsync(await _api.PostRawAsync(second), HttpStatusCode.Conflict, AlreadySet);

        var faults = body.GetProperty("faults").EnumerateArray().ToList();
        Assert.Equal(
            [$"2 {wholeCode} Sales 11 10 line", $"2 {wholeCode} Wholesale 9 8 line", $"3 {partCode} Sales 21 20 cell"],
            faults.Select(fault => $"{fault.GetProperty("row").GetInt32()} {Text(fault, "productCode")} {Text(fault, "priceListName")} {Text(fault, "price")} {Text(fault, "setPrice")} {Text(fault, "fix")}"));
        Assert.All(faults, fault =>
        {
            Assert.Equal("already_set", Text(fault, "kind"));
            Assert.Equal(PriceDocumentApi.Day(date), Text(fault, "date"));
            Assert.Equal(first, fault.GetProperty("documentId").GetGuid());
            Assert.Equal(number, Text(fault, "documentNumber"));
            Assert.Equal($"Widget {Text(fault, "productCode")}", Text(fault, "productName"));
        });
        Assert.Equal($"Line 3, Widget {partCode} ({partCode}): the Sales price for {PriceDocumentApi.Day(date)} is already set, 20 ({number}). Clear the Sales box or unpost that document.", Text(faults[2], "message"));
        Assert.Contains("faults: 3", Text(body, "title"), StringComparison.Ordinal);
        Assert.Equal(
            [$"/lines/1/cells/{_api.Sales}", $"/lines/1/cells/{_api.Wholesale}", $"/lines/2/cells/{_api.Sales}"],
            body.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal).OrderBy(path => path[..9]).ThenBy(path => path.EndsWith(_api.Sales.ToString(), StringComparison.Ordinal) ? 0 : 1));

        Assert.Equal(0, await ItemsAsync($"source_document_id = '{second}'"));
        Assert.Equal("draft", Text(await PriceDocumentApi.ReadAsync(_api.Admin, $"{PriceDocumentApi.Documents}/{second}"), "status"));
        var third = (await _api.PostAsync(await _api.DraftAsync(date.AddDays(1), [(whole, [(_api.Sales, "12")])]))).GetProperty("number").GetString()!;
        Assert.Equal(Serial(number) + 1, Serial(third));
    }

    [Fact]
    public async Task Another_list_another_day_a_switched_off_zero_a_card_price_and_an_unposted_document_do_not_clash()
    {
        var date = _api.Today.AddDays(5);
        var (product, _) = await _api.ProductAsync();
        await _api.CardAsync(_api.Sales, product, "1", date);
        var over = await _api.DraftAsync(date, [(product, [(_api.Sales, "2")])]);
        await _api.PostAsync(over);

        await _api.PostAsync(await _api.DraftAsync(date, [(product, [(_api.Wholesale, "3")])]));
        await _api.PostAsync(await _api.DraftAsync(date.AddDays(1), [(product, [(_api.Sales, "4")])]));
        var (other, _) = await _api.ProductAsync();
        await _api.PostAsync(await _api.DraftAsync(date, [(product, [(_api.Sales, "0")]), (other, [(_api.Sales, "5")])]));

        // The same zero counts as a price when the document says so.
        var zero = await _api.DraftAsync(date, [(product, [(_api.Sales, "0")])], zeroPricesOff: false);
        await PriceDocumentApi.RefusedAsync(await _api.PostRawAsync(zero), HttpStatusCode.Conflict, AlreadySet);

        await _api.UnpostAsync(over);
        await _api.PostAsync(zero);
        Assert.Equal(1, await ItemsAsync($"source_document_id = '{zero}' AND unit_price = 0"));
    }

    [Fact]
    public async Task Two_documents_of_one_day_posted_at_the_same_moment_are_one_post_and_one_refusal()
    {
        var date = _api.Today.AddDays(7);
        var (product, _) = await _api.ProductAsync();
        Guid[] drafts = [await _api.DraftAsync(date, [(product, [(_api.Sales, "2")])]), await _api.DraftAsync(date, [(product, [(_api.Sales, "3")])])];
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_xact_lock(hashtext('catalog.prices:' || '{_api.Company.Tenant.Value}'))", Ct);
        var holder = await TestDatabase.CountAsync(owner, "SELECT pg_backend_pid()::bigint", Ct);

        var posts = drafts.Select(_api.PostRawAsync).ToArray();
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct => await TestDatabase.CountAsync(
                watcher,
                $"WITH RECURSIVE queue(pid) AS (SELECT pid FROM pg_stat_activity WHERE {holder} = ANY(pg_blocking_pids(pid)) UNION SELECT a.pid FROM pg_stat_activity a JOIN queue q ON q.pid = ANY(pg_blocking_pids(a.pid))) SELECT count(*) FROM queue",
                ct),
            waiting => waiting >= 2,
            "both posts waiting for the price lock",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)));
        await held.CommitAsync(Ct);

        var answers = await Task.WhenAll(posts);
        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.OK);
        await PriceDocumentApi.RefusedAsync(Assert.Single(answers, answer => answer.StatusCode != HttpStatusCode.OK), HttpStatusCode.Conflict, AlreadySet);
        Assert.Equal(1, await ItemsAsync($"product_id = '{product}'"));
    }

    [Fact]
    public async Task The_card_does_not_replace_a_documents_price_and_says_which_document_to_unpost()
    {
        var date = _api.Today.AddDays(9);
        var (product, code) = await _api.ProductAsync();
        var document = await _api.DraftAsync(date, [(product, [(_api.Sales, "4.5")])]);
        var number = (await _api.PostAsync(document)).GetProperty("number").GetString();

        var body = await PriceDocumentApi.RefusedAsync(await _api.CardRawAsync(_api.Sales, product, "6", date), HttpStatusCode.Conflict, AlreadySet);

        var fault = Assert.Single(body.GetProperty("faults").EnumerateArray());
        Assert.Equal($"Widget {code} ({code}): the Sales price for {PriceDocumentApi.Day(date)} is already set, 4.5 ({number}). Unpost that document.", Text(body, "title"));
        Assert.Equal("document", Text(fault, "fix"));
        Assert.Equal(document, fault.GetProperty("documentId").GetGuid());
        Assert.Equal("6", Text(fault, "price"));
        Assert.True(body.GetProperty("errors").TryGetProperty("/unitPrice", out _));
        Assert.Equal(1, await ItemsAsync($"source_document_id = '{document}' AND unit_price = 4.5"));

        await _api.UnpostAsync(document);
        await _api.CardAsync(_api.Sales, product, "6", date);
        Assert.Equal(1, await ItemsAsync($"product_id = '{product}' AND unit_price = 6 AND source_document_id IS NULL"));
    }

    [Fact]
    public async Task The_check_and_the_post_tell_the_same_faults_of_every_kind_at_once()
    {
        var past = _api.Today.AddDays(-2);
        var (marked, markedCode) = await _api.ProductAsync();
        var (taken, takenCode) = await _api.ProductAsync();
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(_api.Admin, "/api/catalog/price-settings", new { allowPastDates = true })).StatusCode);
        await _api.PostAsync(await _api.DraftAsync(past, [(taken, [(_api.Sales, "4")])]));
        var draft = await _api.DraftAsync(past, [(marked, [(_api.Sales, "3")]), (taken, [(_api.Sales, "5")])]);
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(_api.Admin, "/api/catalog/price-settings", new { allowPastDates = false })).StatusCode);
        var mark = await BffHarness.PostJsonAsync(_api.Admin, $"/api/catalog/products/{marked}/mark-for-deletion", new { });
        Assert.True(mark.IsSuccessStatusCode, await mark.Content.ReadAsStringAsync(Ct));

        var check = await PriceDocumentApi.ReadAsync(_api.Admin, $"{PriceDocumentApi.Documents}/{draft}/check");
        var refused = await _api.PostRawAsync(draft);
        var body = BffHarness.Json(await refused.Content.ReadAsStringAsync(Ct));

        Assert.False(refused.IsSuccessStatusCode);
        Assert.Equal(check.GetProperty("faults").GetRawText(), body.GetProperty("faults").GetRawText());
        Assert.Equal(["product_marked", "date_past", "already_set"], check.GetProperty("faults").EnumerateArray().Select(fault => Text(fault, "kind")));
        Assert.Contains(markedCode, Text(check.GetProperty("faults")[0], "message"), StringComparison.Ordinal);
        Assert.Contains(takenCode, Text(check.GetProperty("faults")[2], "message"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_check_warns_of_a_price_below_cost_and_a_wholesale_price_above_the_sales_price_with_prices_in_and_out_of_the_document()
    {
        var today = _api.Today;
        var date = today.AddDays(11);
        var (inside, insideCode) = await _api.ProductAsync();
        var (outside, outsideCode) = await _api.ProductAsync();
        var (equal, _) = await _api.ProductAsync();
        var (later, _) = await _api.ProductAsync();
        var (untouched, _) = await _api.ProductAsync();

        // outside: cost 10 and sales 20 are in force; later: its cost price starts only after the document's day.
        await _api.CardAsync(_api.Cost, outside, "10", today);
        await _api.CardAsync(_api.Sales, outside, "20", today);
        await _api.CardAsync(_api.Cost, later, "10", date.AddDays(1));
        await _api.CardAsync(_api.Cost, untouched, "10", today);
        await _api.CardAsync(_api.Sales, untouched, "5", today);
        await _api.CardAsync(_api.Wholesale, equal, "7", today);
        var draft = await _api.DraftAsync(date, [
            (inside, [(_api.Cost, "9"), (_api.Sales, "8"), (_api.Wholesale, "8.5")]),
            (outside, [(_api.Wholesale, "21")]),
            (equal, [(_api.Cost, "7"), (_api.Sales, "7")]),
            (later, [(_api.Sales, "1")]),
            (untouched, [(_api.Wholesale, null)])]);

        var check = await PriceDocumentApi.ReadAsync(_api.Admin, $"{PriceDocumentApi.Documents}/{draft}/check");

        Assert.Empty(check.GetProperty("faults").EnumerateArray());
        Assert.Equal([$"1 {insideCode} Sales 8 False < Cost 9 False", $"1 {insideCode} Wholesale 8.5 False < Cost 9 False"], Warnings(check, "belowCost"));
        Assert.Equal([$"1 {insideCode} Wholesale 8.5 False < Sales 8 False", $"2 {outsideCode} Wholesale 21 False < Sales 20 True"], Warnings(check, "wholesaleAboveSale"));

        // A warning refuses nothing.
        await _api.PostAsync(draft);
        await PriceDocumentApi.RefusedAsync(await _api.Admin.GetAsync($"{PriceDocumentApi.Documents}/{draft}/check", Ct), HttpStatusCode.Conflict, "catalog.price_setting.not_draft");
    }

    [Fact]
    public async Task The_check_says_nothing_of_cost_without_the_cost_right_and_nothing_at_all_to_another_company()
    {
        var date = _api.Today.AddDays(13);
        var (product, _) = await _api.ProductAsync();
        await _api.PostAsync(await _api.DraftAsync(date, [(product, [(_api.Cost, "10.1234")])]));
        var draft = await _api.DraftAsync(date, [(product, [(_api.Cost, "9.4321"), (_api.Sales, "5"), (_api.Wholesale, "6")])]);
        var path = $"{PriceDocumentApi.Documents}/{draft}/check";

        var all = await PriceDocumentApi.ReadAsync(_api.Admin, path);
        Assert.Single(all.GetProperty("faults").EnumerateArray());
        Assert.Equal(2, all.GetProperty("belowCost").GetArrayLength());

        using var without = await _api.MemberWithAsync("catalog.read", "catalog.write", "catalog.prices.post");
        var seen = await PriceDocumentApi.ReadAsync(without, path);
        Assert.False(seen.TryGetProperty("belowCost", out _));
        Assert.Empty(seen.GetProperty("faults").EnumerateArray());
        Assert.Single(seen.GetProperty("wholesaleAboveSale").EnumerateArray());
        Assert.DoesNotContain("Cost", seen.GetProperty("wholesaleAboveSale").GetRawText(), StringComparison.Ordinal);

        // Its post is refused for the right alone, with no word of the clash in the cost list.
        var refused = await BffHarness.PostJsonAsync(without, $"{PriceDocumentApi.Documents}/{draft}/post", new { });
        var text = await refused.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.DoesNotContain("faults", text, StringComparison.Ordinal);
        Assert.DoesNotContain("10.1234", text, StringComparison.Ordinal);

        using var stranger = (await host.OpenCompanyAsync("price-faults-other")).Browser;
        await PriceDocumentApi.RefusedAsync(await stranger.GetAsync(path, Ct), HttpStatusCode.NotFound, "catalog.price_setting.not_found");
    }

    private static List<string> Warnings(JsonElement check, string name) =>
        [.. check.GetProperty(name).EnumerateArray().Select(warning =>
            $"{warning.GetProperty("row").GetInt32()} {Text(warning, "productCode")} {Side(warning.GetProperty("price"))} < {Side(warning.GetProperty("other"))}")];

    private static string Side(JsonElement price) => $"{Text(price, "priceListName")} {Text(price, "price")} {price.GetProperty("inForce").GetBoolean()}";

    private static string Text(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    private static int Serial(string number) => int.Parse(number[(number.LastIndexOfAny(['/', '-']) + 1)..], System.Globalization.CultureInfo.InvariantCulture);

    private async Task<long> ItemsAsync(string where)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_list_items WHERE tenant_id = '{_api.Company.Tenant.Value}' AND {where}", Ct);
    }
}
