using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// The documents of <c>GET /api/search</c> (decision 176): every kind found by its number and by the names on it, under the rights and
/// the location rule of its own list, never with an amount.
/// </summary>
public sealed class SearchDocumentsTests(PostgresFixture postgres, GoldenCompany golden)
    : IAsyncLifetime, IClassFixture<GoldenCompany>, IClassFixture<PostgresFixture>
{
    private const string PriceDocuments = "/api/catalog/price-setting/documents";

    private static readonly string[] HitProperties = ["id", "kind", "number", "date", "name", "reference"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => golden.EnsureAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Every_document_is_found_by_its_number_by_its_own_company_only()
    {
        await using var company = await golden.OpenCompanyAsync(postgres, "search-documents");
        await using var other = await golden.OpenCompanyAsync(postgres, "search-documents-other");
        var seeded = await SeedAsync(company);
        List<string> wrong = [];

        foreach (var document in seeded.Documents)
        {
            var hits = Documents(await SearchAsync(company.Client, document.Number));
            if (!hits.Any(hit => Is(hit, document)))
            {
                wrong.Add($"not found: {document}");
            }

            wrong.AddRange(hits
                .Where(hit => hit.EnumerateObject().Any(property => !HitProperties.Contains(property.Name)))
                .Select(hit => $"more than a hit may say: {hit}"));
            wrong.AddRange(Documents(await SearchAsync(other.Client, document.Number))
                .Select(hit => $"another company's {document.Kind} number finds: {hit}"));
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    public async Task A_document_is_found_by_the_names_on_it()
    {
        await using var company = await golden.OpenCompanyAsync(postgres, "search-names");
        var seeded = await SeedAsync(company);
        var client = company.Client;

        var byCustomer = await SearchAsync(client, "kappa");
        AssertIds(byCustomer, "order", seeded.Ids("order"));
        AssertIds(byCustomer, "invoice", [.. seeded.Ids("invoice"), .. seeded.Drafts]);
        AssertIds(byCustomer, "credit_note", seeded.Ids("credit_note"));
        AssertIds(byCustomer, "receipt", []);
        var draft = Documents(byCustomer).Single(hit => hit.GetProperty("id").GetGuid() == seeded.Drafts[0]);
        Assert.Null(Text(draft, "number"));
        Assert.Equal("Kappa Trade", Text(draft, "name"));

        var bySupplier = await SearchAsync(client, "omega");
        AssertIds(bySupplier, "receipt", seeded.Ids("receipt"));

        var byTheirNumber = Assert.Single(Documents(await SearchAsync(client, "sup-a-77")));
        Assert.Equal("receipt", Text(byTheirNumber, "kind"));
        Assert.Equal(seeded.Ids("receipt")[0], byTheirNumber.GetProperty("id").GetGuid());
        Assert.Equal(("Omega Supply", "SUP-A-77"), (Text(byTheirNumber, "name"), Text(byTheirNumber, "reference")));

        // Renamed, the customer keeps the old name on what was posted and has the new one everywhere else.
        var record = await client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/customer/{seeded.Customer}", Ct);
        var renamed = await company.PutJsonAsync(
            $"/api/metadata/records/customer/{seeded.Customer}",
            new
            {
                version = record.GetProperty("version").GetInt32(),
                data = new Dictionary<string, object?>
                {
                    ["name"] = "Sigma Trade",
                    ["kind"] = "legal",
                    ["country"] = "PL",
                    ["taxId"] = "1111111111",
                    ["isActive"] = true,
                },
            });
        Assert.True(renamed.StatusCode == HttpStatusCode.OK, await renamed.Content.ReadAsStringAsync(Ct));

        var byOldName = await SearchAsync(client, "kappa");
        AssertIds(byOldName, "order", []);
        AssertIds(byOldName, "invoice", seeded.Ids("invoice"));
        AssertIds(byOldName, "credit_note", seeded.Ids("credit_note"));

        var byNewName = await SearchAsync(client, "sigma");
        AssertIds(byNewName, "order", seeded.Ids("order"));
        AssertIds(byNewName, "invoice", [.. seeded.Ids("invoice"), .. seeded.Drafts]);
    }

    [Fact]
    public async Task A_member_finds_only_what_the_rights_and_the_locations_show()
    {
        await using var company = await golden.OpenCompanyAsync(postgres, "search-members");
        var seeded = await SeedAsync(company);
        List<string> wrong = [];

        async Task SeesAsync(string who, string[] permissions, Guid? shop, Func<Document, bool> expected)
        {
            var member = await MemberAsync(company.Handler, company.Client, "Sales");
            await GrantAsync(company.Handler, company.Client, member.Email, permissions);
            if (shop is { } own)
            {
                await RestrictAsync(company.Handler, member.Email, own);
            }

            using var browser = member.Browser;
            foreach (var document in seeded.Documents)
            {
                var result = await SearchAsync(browser, document.Number);
                var found = result.TryGetProperty("documents", out var hits) && hits.EnumerateArray().Any(hit => Is(hit, document));
                if (found != expected(document))
                {
                    wrong.Add($"{who}: {document.Kind} of {document.Of} {(found ? "found" : "missing")}");
                }
            }
        }

        string[] sales = ["order", "invoice", "credit_note"];
        string[] stock = ["receipt", "issue", "transfer", "count"];
        string[] money = ["supplier_payment", "expense", "money_transfer", "owner_money"];

        await SeesAsync("parties.read", ["parties.read"], null, _ => false);
        await SeesAsync("sales.read", ["sales.read"], null, document => sales.Contains(document.Kind));
        await SeesAsync("inventory.read", ["inventory.read"], null, document => stock.Contains(document.Kind));
        await SeesAsync("catalog.read", ["catalog.read"], null, document => document.Kind == "price_document");
        await SeesAsync("payments.out", ["payments.out"], null, document => money.Contains(document.Kind));
        await SeesAsync(
            "payments.shop_expense of shop A",
            ["payments.shop_expense"],
            seeded.ShopA,
            document => document.Kind == "expense" && document.Of == Of.ShopA);

        // Every right, one shop: what the other shop holds alone and what is paid for the whole company are not there.
        string[] every = ["sales.read", "inventory.read", "catalog.read", "payments.out"];
        await SeesAsync(
            "everything of shop A",
            every,
            seeded.ShopA,
            document => document.Of is Of.ShopA or Of.BothShops or Of.NoShop);

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [Fact]
    public async Task A_sixth_hit_of_a_kind_says_the_list_holds_more()
    {
        await using var company = await golden.OpenCompanyAsync(postgres, "search-more");
        var shop = await company.CreateWarehouseAsync("A");
        var product = await company.CreateProductAsync("MORE-1");
        var customer = await company.CreateCustomerAsync("Xylo Trade", "1111111111");
        for (var index = 0; index < 5; index++)
        {
            await company.AdvanceOrderAsync(customer, shop, product);
        }

        var five = await SearchAsync(company.Client, "xylo");
        Assert.Equal(5, Documents(five).Count);
        Assert.Empty(More(five));

        await company.AdvanceOrderAsync(customer, shop, product);

        var six = await SearchAsync(company.Client, "xylo");
        Assert.Equal(5, Documents(six).Count);
        Assert.Equal(["order"], More(six));

        // One letter searches no document, though it names the customer; two do.
        Assert.Empty(Documents(await SearchAsync(company.Client, "x")));
        Assert.NotEmpty(Documents(await SearchAsync(company.Client, "xy")));
    }

    [Fact]
    public async Task A_text_that_names_more_than_200_parties_takes_200_those_that_start_with_it_first()
    {
        await using var company = await golden.OpenCompanyAsync(postgres, "search-names-cap");
        var shop = await company.CreateWarehouseAsync("A");
        var product = await company.CreateProductAsync("CAP-1");
        List<Guid> holding = [];

        // Made last to first, so the order of creation is not the order of the names. No tax id: one is allowed only once.
        for (var index = 199; index >= 0; index--)
        {
            holding.Insert(0, await company.CreateCustomerAsync($"Ash Yew {index:000}", taxId: ""));
        }

        // Sorts after all of them by name, and still comes first: its name starts with the text.
        var starting = await company.CreateCustomerAsync("Yew", taxId: "");

        var whole = await company.AdvanceOrderAsync(starting, shop, product);
        var last = await company.AdvanceOrderAsync(holding[198], shop, product);
        var beyond = await company.AdvanceOrderAsync(holding[199], shop, product);

        AssertIds(await SearchAsync(company.Client, "yew"), "order", [whole, last]);

        // More of the name brings the party in.
        AssertIds(await SearchAsync(company.Client, "yew 199"), "order", [beyond]);
    }

    [Fact]
    public async Task A_whole_name_with_a_dotless_i_is_among_the_200()
    {
        await using var company = await golden.OpenCompanyAsync(postgres, "search-names-dotless");
        var shop = await company.CreateWarehouseAsync("A");
        var product = await company.CreateProductAsync("CAP-1");

        for (var index = 0; index < 200; index++)
        {
            await company.CreateCustomerAsync($"Aliyev {index:000}", taxId: "");
        }

        // As a letter of its own "ı" sorts after "i", which would put this name behind all 200.
        var whole = await company.CreateCustomerAsync("Alı", taxId: "");
        var order = await company.AdvanceOrderAsync(whole, shop, product);

        AssertIds(await SearchAsync(company.Client, "alı"), "order", [order]);
    }

    [Fact]
    public async Task A_search_the_browser_drops_stops_in_the_database()
    {
        await using var company = await golden.OpenCompanyAsync(postgres, "search-dropped");
        await using var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await holder.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(holder, "LOCK TABLE sales.orders IN ACCESS EXCLUSIVE MODE", Ct);
        using var dropped = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        Task WaitingAsync(long backends) => Eventually.UntilAsync(
            ct => TestDatabase.CountAsync(
                watcher,
                $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {holder.ProcessID} = ANY(pg_blocking_pids(pid))",
                ct),
            waiting => waiting == backends,
            $"{backends} searches waiting for the orders",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)),
            describe: waiting => $"waiting backends={waiting}");

        var search = company.Client.GetAsync("/api/search?q=zq", dropped.Token);
        await WaitingAsync(1);
        await dropped.CancelAsync();

        // The lock is still held: only a cancelled statement stops waiting for it.
        await WaitingAsync(0);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);
    }

    /// <summary>Opening stock exists in Azerbaijan and Ukraine alone, so it has a company of its own.</summary>
    [Fact]
    public async Task Opening_stock_is_found_by_its_number_in_the_shops_a_member_sees()
    {
        await using var polish = await golden.OpenCompanyAsync(postgres, "search-opening-host");
        await using var company = SalesHarness.OnHost(polish.Handler, "search-opening", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync("2026-01-01");
        await company.StartedAsync(DateOnly.ParseExact(company.TodayPlus(-10), "yyyy-MM-dd", CultureInfo.InvariantCulture));
        var shopA = await company.CreateWarehouseAsync("A");
        var shopB = await company.CreateWarehouseAsync("B");
        var product = await company.CreateProductAsync("SD-3", vatRate: "18");
        var seeded = new Seeded(shopA, Guid.Empty);
        foreach (var (shop, of) in new[] { (shopA, Of.ShopA), (shopB, Of.ShopB) })
        {
            var opening = await PostedAsync(company, "/api/inventory/opening-stock", new
            {
                warehouseId = shop,
                asOf = company.TodayPlus(-10),
                lines = new[] { new { productId = product, quantity = "5", unitCost = "2.00" } },
            });
            seeded.Add("opening", opening, "documentId", of);
        }

        var member = await MemberAsync(company.Handler, company.Client, "Sales");
        await GrantAsync(company.Handler, company.Client, member.Email, ["inventory.read"]);
        await RestrictAsync(company.Handler, member.Email, shopA);
        using var browser = member.Browser;

        foreach (var document in seeded.Documents)
        {
            AssertIds(await SearchAsync(company.Client, document.Number), "opening", [document.Id]);
            AssertIds(await SearchAsync(browser, document.Number), "opening", document.Of == Of.ShopA ? [document.Id] : []);
        }
    }

    /// <summary>
    /// Two shops with one document of every other kind each, stock moved from the first to the second and from the second to a third place,
    /// and the two kinds that belong to no shop: a price document and a payment to a supplier.
    /// </summary>
    private static async Task<Seeded> SeedAsync(SalesHarness company)
    {
        await company.MapExpensesAsync();
        await company.MapOwnerMoneyAsync();
        await company.OpenForShopsAsync("utilities");
        var shopA = await company.CreateWarehouseAsync("A");
        var shopB = await company.CreateWarehouseAsync("B");
        var third = await company.CreateWarehouseAsync("C");
        var product = await company.CreateProductAsync("SD-1");
        var opened = await company.CreateProductAsync("SD-2");
        var customer = await company.CreateCustomerAsync("Kappa Trade", "1111111111");
        var supplier = await company.SupplierAsync("Omega Supply");
        var seeded = new Seeded(shopA, customer);

        foreach (var (shop, of, their, cost) in new[] { (shopA, Of.ShopA, "SUP-A-77", "73.19"), (shopB, Of.ShopB, "SUP-B-88", "26.81") })
        {
            var receipt = await PostedAsync(company, "/api/inventory/receipts", new
            {
                warehouseId = shop,
                documentDate = company.Today,
                supplierId = supplier,
                supplierDocumentNumber = their,
                lines = new[] { new { productId = product, quantity = "10", unitCost = cost } },
            });
            seeded.Add("receipt", receipt, "documentId", of);

            var issue = await PostedAsync(company, "/api/inventory/issues", new
            {
                warehouseId = shop,
                lines = new[] { new { productId = product, quantity = "1" } },
            });
            seeded.Add("issue", issue, "documentId", of);

            var count = await RefundCompany.CreatedAsync(company.PostJsonAsync("/api/inventory/counts", new
            {
                warehouseId = shop,
                lines = new[] { new { productId = opened, countedQuantity = "0" } },
            }));
            var countId = count.GetProperty("id").GetGuid();
            await company.TrackedAsync(async () => await OkAsync(company.PostJsonAsync($"/api/inventory/counts/{countId}/post", new { })));
            seeded.Add("count", await ReadAsync(company, $"/api/inventory/counts/{countId}"), "id", of);

            var order = await company.AdvanceOrderAsync(customer, shop, product);
            seeded.Add("order", await ReadAsync(company, $"/api/sales/orders/{order}"), "id", of);

            var draft = await company.DraftAsync(customer, shop, product, 3m, 20m, company.Today);
            JsonElement invoice = default;
            await company.TrackedAsync(async () => invoice = await company.PostAndReadAsync(draft));
            seeded.Add("invoice", invoice, "id", of);

            var creditId = (await RefundCompany.CreatedAsync(company.PostJsonAsync($"/api/sales/invoices/{draft}/credit-notes", new
            {
                issueDate = company.Today,
                lines = new[] { new { invoiceLineId = invoice.GetProperty("lines")[0].GetProperty("id").GetGuid(), quantity = "1" } },
            }))).GetProperty("id").GetGuid();
            JsonElement credit = default;
            await company.TrackedAsync(async () => credit = await company.PostAndReadAsync(creditId));
            seeded.Add("credit_note", credit, "id", of);

            seeded.Drafts.Add(await company.DraftAsync(customer, shop, product, 1m, 20m, company.Today));

            JsonElement owner = default;
            await company.TrackedAsync(async () =>
                owner = await RefundCompany.CreatedAsync(company.OwnerAsync("in", "500.00", "cash", shop)));
            seeded.Add("owner_money", owner, "id", of);

            seeded.Add("expense", await company.CreatedExpenseAsync(company.Today, "7.13", "utilities", shop: shop), "id", of);

            JsonElement moved = default;
            await company.TrackedAsync(async () =>
                moved = await RefundCompany.CreatedAsync(company.TransferAsync(Place.Till(shop), Place.Bank, "3.17")));
            seeded.Add("money_transfer", moved, "id", of);
        }

        foreach (var (from, to, of) in new[] { (shopA, shopB, Of.BothShops), (shopB, third, Of.ShopB) })
        {
            var transfer = await PostedAsync(company, "/api/inventory/transfers", new
            {
                warehouseId = from,
                targetWarehouseId = to,
                lines = new[] { new { productId = product, quantity = "1" } },
            });
            seeded.Add("transfer", transfer, "documentId", of);
        }

        var list = (await RefundCompany.CreatedAsync(company.PostJsonAsync("/api/catalog/price-lists", new { name = "Retail", isDefault = false })))
            .GetProperty("id").GetGuid();
        var prices = (await RefundCompany.CreatedAsync(company.PostJsonAsync(PriceDocuments, new
        {
            documentDate = company.Today,
            zeroPricesOff = true,
            priceListIds = new[] { list },
            lines = new[] { new { productId = product, cells = new[] { new { priceListId = list, newUnitPrice = "90" } } } },
        }))).GetProperty("id").GetGuid();
        await OkAsync(company.PostJsonAsync($"{PriceDocuments}/{prices}/post", new { }));
        seeded.Add("price_document", await ReadAsync(company, $"{PriceDocuments}/{prices}"), "id", Of.NoShop);

        // Debts to suppliers are kept for companies that are not VAT payers. Ten pieces at 73.19 and ten at 26.81 are owed: 1000.00.
        await company.StopVatAsync(company.Today);
        JsonElement payment = default;
        await company.TrackedAsync(async () =>
            payment = await RefundCompany.CreatedAsync(company.PaySupplierAsync(supplier, "10.00", "1000.00")));
        seeded.Add("supplier_payment", payment, "id", Of.WholeCompany);

        return seeded;
    }

    private static async Task<JsonElement> PostedAsync(SalesHarness company, string path, object body)
    {
        JsonElement document = default;
        await company.TrackedAsync(async () => document = await RefundCompany.CreatedAsync(company.PostJsonAsync(path, body)));
        return document;
    }

    private static async Task OkAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static Task<JsonElement> ReadAsync(SalesHarness company, string path) => company.Client.GetFromJsonAsync<JsonElement>(path, Ct);

    private static async Task<JsonElement> SearchAsync(HttpClient client, string text)
    {
        var response = await client.GetAsync($"/api/search?q={Uri.EscapeDataString(text)}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static List<JsonElement> Documents(JsonElement result) => [.. result.GetProperty("documents").EnumerateArray()];

    private static List<string?> More(JsonElement result) => [.. result.GetProperty("more").EnumerateArray().Select(kind => kind.GetString())];

    private static bool Is(JsonElement hit, Document document) =>
        hit.GetProperty("kind").GetString() == document.Kind && hit.GetProperty("id").GetGuid() == document.Id;

    private static string? Text(JsonElement hit, string name) => hit.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static void AssertIds(JsonElement result, string kind, IEnumerable<Guid> expected) =>
        Assert.Equal(
            expected.Order(),
            Documents(result).Where(hit => Text(hit, "kind") == kind).Select(hit => hit.GetProperty("id").GetGuid()).Order());

    /// <summary>Whose a document is, which decides who sees it.</summary>
    private enum Of
    {
        ShopA,
        ShopB,
        BothShops,

        /// <summary>Of no shop, and every member reads its list.</summary>
        NoShop,

        /// <summary>Of no shop, and its list is for members without a location limit.</summary>
        WholeCompany,
    }

    private sealed record Document(string Kind, Guid Id, string Number, Of Of);

    private sealed record Seeded(Guid ShopA, Guid Customer)
    {
        public List<Document> Documents { get; } = [];

        public List<Guid> Drafts { get; } = [];

        public void Add(string kind, JsonElement document, string id, Of of)
        {
            var number = document.GetProperty("number").GetString();
            Assert.False(string.IsNullOrEmpty(number), $"the {kind} has no number: {document}");
            Documents.Add(new Document(kind, document.GetProperty(id).GetGuid(), number!, of));
        }

        public List<Guid> Ids(string kind) => [.. Documents.Where(document => document.Kind == kind).Select(document => document.Id)];
    }
}
