using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Sales.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Names are found when typed without the letters of Azerbaijani (decision 179): invoices and orders in their lists and in the
/// search box, then the other lists that search by name. The invoice search reads its own index (ERPCO-733), and the invoice list
/// is searched by goods and total too (decision 221).
/// </summary>
public sealed class InvoiceSearchTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Name = "Şəfəq Muğan MMC";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_name_is_found_without_the_letters_of_Azerbaijani_by_the_current_and_the_printed_name()
    {
        await using var sales = await OpenAsync("search-letters");
        var (warehouse, product) = await StockAsync(sales);
        var customer = await sales.CreateCustomerAsync(Name);
        var posted = await sales.DraftAsync(customer, warehouse, product, 1m, 10m);
        var number = (await sales.PostAndReadAsync(posted)).GetProperty("number").GetString()!;
        var draft = await sales.DraftAsync(customer, warehouse, product, 1m, 10m);
        var order = await OrderAsync(sales, customer, product);
        var granted = await sales.Sales.PostJsonAsync($"/api/parties/{customer}/roles", new { role = "supplier" });
        Assert.Equal(HttpStatusCode.OK, granted.StatusCode);

        foreach (var typed in new[] { "sefeq", "SEFEQ", "mugan", "Şəfəq", "S\u0327əfəq" })
        {
            Assert.Equal(Sorted(posted, draft), Sorted(await ListedAsync(sales.Client, "invoices", typed)));
            Assert.Equal([order], await ListedAsync(sales.Client, "orders", typed));
            var box = await BoxAsync(sales.Client, typed);
            Assert.Equal(Sorted(posted, draft), Sorted(Found(box, "invoice")));
            Assert.Equal([order], Found(box, "order"));
            Assert.Equal([customer], Hits(box, "customers"));
            Assert.Equal([customer], Hits(box, "suppliers"));
        }

        Assert.Equal([posted], await ListedAsync(sales.Client, "invoices", number.ToLowerInvariant()));

        // Words in any order, each anywhere in the name.
        Assert.Equal(Sorted(posted, draft), Sorted(await ListedAsync(sales.Client, "invoices", "mmc sefeq")));
        Assert.Equal([order], await ListedAsync(sales.Client, "orders", "mugan sefeq"));
        var reordered = await BoxAsync(sales.Client, "mmc mugan");
        Assert.Equal(Sorted(posted, draft), Sorted(Found(reordered, "invoice")));
        Assert.Equal([order], Found(reordered, "order"));
        Assert.Equal([customer], Hits(reordered, "customers"));
        Assert.Equal([customer], Hits(reordered, "suppliers"));
        Assert.Empty(await ListedAsync(sales.Client, "invoices", "sefeq other"));

        // Renamed, only the posted invoice keeps the old name: it is found by the printed name alone.
        await RenameAsync(sales, customer, "Other Trade");
        Assert.Equal([posted], await ListedAsync(sales.Client, "invoices", "sefeq"));
        Assert.Equal([posted], Found(await BoxAsync(sales.Client, "mugan"), "invoice"));
        Assert.Empty(await ListedAsync(sales.Client, "orders", "sefeq"));
    }

    [Fact]
    public async Task A_name_stored_as_letters_and_separate_accents_is_found_and_wildcards_are_literal()
    {
        await using var sales = await OpenAsync("search-literal");
        var (warehouse, product) = await StockAsync(sales);
        var accented = await sales.DraftAsync(await sales.CreateCustomerAsync("Gu\u0308lnar", "2222222222"), warehouse, product, 1m, 10m);
        var signs = await sales.DraftAsync(await sales.CreateCustomerAsync(@"50%_\ Trade", "3333333333"), warehouse, product, 1m, 10m);

        Assert.Equal([accented], await ListedAsync(sales.Client, "invoices", "gulnar"));
        // Signs stay literal when they are typed as words of their own, in any order.
        Assert.Equal([signs], await ListedAsync(sales.Client, "invoices", @"trade 50% _\"));
        Assert.Empty(await ListedAsync(sales.Client, "invoices", "trade 5_"));
        foreach (var typed in new[] { "%", "_", @"\", @"50%_\" })
        {
            Assert.Equal([signs], await ListedAsync(sales.Client, "invoices", typed));
        }
    }

    [Fact]
    public async Task Record_lists_the_box_the_stock_report_and_supplier_numbers_read_the_same_letters()
    {
        await using var sales = await OpenAsync("search-everywhere");
        var warehouse = await sales.Sales.CreateWarehouseAsync();
        var supplier = await sales.CreateCustomerAsync(Name);
        var granted = await sales.Sales.PostJsonAsync($"/api/parties/{supplier}/roles", new { role = "supplier" });
        Assert.Equal(HttpStatusCode.OK, granted.StatusCode);
        var created = await sales.Sales.PostJsonAsync(
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = "Ç-1",
                    ["name"] = "Şəkər tozu",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "np",
                    ["isActive"] = true,
                },
            });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var product = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var received = await sales.Sales.PostJsonAsync(
            "/api/inventory/receipts",
            new
            {
                warehouseId = warehouse,
                supplierId = supplier,
                supplierDocumentNumber = "Ğ-77",
                documentDate = "2026-01-01",
                lines = new[] { new { productId = product, quantity = "5", unitCost = "1" } },
            });
        Assert.True(received.StatusCode == HttpStatusCode.Created, await received.Content.ReadAsStringAsync(Ct));

        foreach (var typed in new[] { "seker", "SEKER", "Şəkər", "c-1" })
        {
            Assert.Equal([product], await ItemsAsync(sales.Client, "/api/metadata/records/product?q=", typed));
            Assert.Equal([product], await ItemsAsync(sales.Client, "/api/catalog/products/not-subject?search=", typed));
            Assert.Equal([product], Hits(await BoxAsync(sales.Client, typed), "products"));
        }

        Assert.Equal([supplier], await ItemsAsync(sales.Client, "/api/metadata/records/customer?q=", "mugan"));
        Assert.Single(Found(await BoxAsync(sales.Client, "g-77"), "receipt"));
        var parties = await BoxAsync(sales.Client, "sefeq mugan");
        Assert.Equal([supplier], Hits(parties, "customers"));
        Assert.Equal([supplier], Hits(parties, "suppliers"));

        foreach (var (typed, rows) in new[] { ("seker", 1), ("sugar", 0) })
        {
            var report = await sales.Client.GetFromJsonAsync<JsonElement>(
                $"/api/reporting/stock?asOf={sales.Sales.Today}&product={typed}", Ct);
            Assert.Equal(rows, report.GetProperty("rows").GetArrayLength());
        }

        await sales.PostAndReadAsync(await sales.DraftAsync(supplier, warehouse, product, 1m, 10m));
        // The draft helper dates its invoice 2026-11-28.
        foreach (var (typed, rows) in new[] { ("seker", 1), ("c-1", 1), ("sugar", 0) })
        {
            var sold = await sales.Client.GetFromJsonAsync<JsonElement>(
                $"/api/reporting/sales-by-product?from=2026-11-28&to=2026-11-28&search={typed}", Ct);
            Assert.Equal(rows, sold.GetProperty("rows").GetArrayLength());
        }
    }

    [Fact]
    public async Task Another_company_and_another_shop_find_nothing()
    {
        await using var sales = await OpenAsync("search-scope");
        await using var other = await OpenBesideAsync(sales, "search-scope-other");
        var (warehouse, product) = await StockAsync(sales);
        var elsewhere = await sales.CreateWarehouseAsync("B");
        var customer = await sales.CreateCustomerAsync(Name);
        var posted = await sales.DraftAsync(customer, warehouse, product, 1m, 10m);
        await sales.PostAndReadAsync(posted);
        await sales.DraftAsync(customer, warehouse, product, 1m, 10m);
        await OrderAsync(sales, customer, product, warehouse);

        Assert.Empty(await ListedAsync(other.Client, "invoices", "sefeq"));
        Assert.Empty(await ListedAsync(other.Client, "orders", "sefeq"));
        Assert.Empty((await BoxAsync(other.Client, "sefeq")).GetProperty("documents").EnumerateArray());

        var member = await MemberAsync(sales.Handler, sales.Client, "Sales");
        await RestrictAsync(sales.Handler, member.Email, elsewhere);
        using var browser = member.Browser;
        Assert.Empty(await ListedAsync(browser, "invoices", "sefeq"));
        Assert.Empty(await ListedAsync(browser, "orders", "sefeq"));
        var box = await BoxAsync(browser, "sefeq");
        Assert.Empty(Found(box, "invoice"));
        Assert.Empty(Found(box, "order"));
    }

    [Fact]
    public async Task An_invoice_is_found_by_its_goods_and_by_its_total()
    {
        await using var sales = await OpenAsync("search-goods");
        await using var other = await OpenBesideAsync(sales, "search-goods-other");
        var warehouse = await sales.Sales.CreateWarehouseAsync();
        var elsewhere = await sales.CreateWarehouseAsync("B");
        var plaster = await ProductAsync(sales, "ZQ-88", "Gips Şəfəq 30 kq");
        var paint = await ProductAsync(sales, "ZQ-99", "Boya");
        await sales.Sales.ReceiveAsync(warehouse, plaster, 10m, 1m);
        var customer = await sales.CreateCustomerAsync("Walk-in");
        // 23 % VAT on top: 12.30 and 1230.00.
        var small = await sales.DraftAsync(customer, warehouse, plaster, 1m, 10m);
        await sales.PostAndReadAsync(small);
        var large = await sales.DraftAsync(customer, warehouse, paint, 1m, 1000m);

        foreach (var typed in new[] { "gips", "GIPS", "sefeq", "30 gips" })
        {
            Assert.Equal([small], await ListedAsync(sales.Client, "invoices", typed));
        }

        foreach (var typed in new[] { "12,30", "12.3" })
        {
            Assert.Equal([small], await ListedAsync(sales.Client, "invoices", typed));
        }

        foreach (var typed in new[] { "1230", "1 230,00", "1.230", "boya" })
        {
            Assert.Equal([large], await ListedAsync(sales.Client, "invoices", typed));
        }

        // Words of two products, a code no row shows, a part of a total, and a number that only the goods' name holds.
        foreach (var typed in new[] { "gips boya", "zq-88", "12,3 gips", "123", "30" })
        {
            Assert.Empty(await ListedAsync(sales.Client, "invoices", typed));
        }

        // The other filters still hold, as in the window that chooses the invoice to return.
        var drafts = await sales.Client.GetFromJsonAsync<JsonElement>("/api/sales/invoices?q=gips&status=draft", Ct);
        Assert.Equal(0, drafts.GetArrayLength());
        var posted = await sales.Client.GetFromJsonAsync<JsonElement>("/api/sales/invoices?q=gips&kind=invoice&status=posted", Ct);
        Assert.Equal(1, posted.GetArrayLength());

        // Another company and a member of another shop find neither.
        var member = await MemberAsync(sales.Handler, sales.Client, "Sales");
        await RestrictAsync(sales.Handler, member.Email, elsewhere);
        using var browser = member.Browser;
        foreach (var typed in new[] { "gips", "12,30" })
        {
            Assert.Empty(await ListedAsync(other.Client, "invoices", typed));
            Assert.Empty(await ListedAsync(browser, "invoices", typed));
        }
    }

    /// <summary>
    /// The goods are asked of each invoice, not gathered first: in a company with 200,000 lines of a common word the gathered list
    /// outgrows work_mem and is read again for every invoice, 20 seconds for one page. Test-sized data is quick either way.
    /// </summary>
    [Fact]
    public async Task The_goods_of_a_search_are_asked_of_each_invoice()
    {
        var sent = new SearchCommands();
        await using var sales = await OpenAsync(
            "search-goods-form",
            services => services.ConfigureDbContext<SalesDbContext>(options => options.AddInterceptors(sent)));
        await ProductAsync(sales, "ZQ-88", "Gips 30 kq");

        await ListedAsync(sales.Client, "invoices", "gips");

        var (text, _) = Assert.Single(sent.All);
        Assert.Matches(@"EXISTS \(\s+SELECT 1\s+FROM sales\.invoice_lines AS (\w+)\s+WHERE \1\.invoice_id = i\.id AND ", text);
    }

    [Fact]
    public async Task A_list_finds_a_draft_of_a_customer_past_the_search_boxs_limit_of_names()
    {
        await using var sales = await OpenAsync("search-many");
        var (warehouse, product) = await StockAsync(sales);
        Guid last = default;
        var taxIds = TaxIds().Take(201).ToList();
        for (var i = 0; i <= 200; i++)
        {
            last = await sales.CreateCustomerAsync($"Bulk {i:000}", taxIds[i]);
        }

        var draft = await sales.DraftAsync(last, warehouse, product, 1m, 10m);

        Assert.Equal([draft], await ListedAsync(sales.Client, "invoices", "bulk"));
    }

    [Fact]
    public async Task The_change_log_of_a_new_invoice_names_no_stored_search_text()
    {
        await using var sales = await OpenAsync("search-trail");
        var (warehouse, product) = await StockAsync(sales);
        var draft = await sales.DraftAsync(await sales.CreateCustomerAsync(Name), warehouse, product, 1m, 10m);

        var log = await sales.Client.GetFromJsonAsync<JsonElement>($"/api/audit/entries?entityType=Invoice&entityId={draft}", Ct);

        var fields = Assert.Single(log.GetProperty("items").EnumerateArray()).GetProperty("changes").EnumerateArray()
            .Select(change => change.GetProperty("field").GetString()!)
            .ToList();
        Assert.Contains("CustomerId", fields);
        Assert.DoesNotContain(fields, field => field.StartsWith("Search", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_first_step_of_an_invoice_search_reads_the_search_index_alone()
    {
        var sent = new SearchCommands();
        await using var sales = await OpenAsync(
            "search-plan",
            services => services.ConfigureDbContext<SalesDbContext>(options => options.AddInterceptors(sent)));
        var (warehouse, product) = await StockAsync(sales);
        var draft = await sales.DraftAsync(await sales.CreateCustomerAsync(Name), warehouse, product, 1m, 10m);
        await ListedAsync(sales.Client, "invoices", "nothing has this");
        await BoxAsync(sales.Client, "nothing has this");
        // Every filter the list can add must be answered by the index too.
        var filtered = await sales.Client.GetAsync(
            $"/api/sales/invoices?q=nothing&status=draft&from=2000-01-01&to=2100-01-01&warehouseId={warehouse}", Ct);
        Assert.Equal(HttpStatusCode.OK, filtered.StatusCode);
        var tenant = sales.Tenant;
        await sales.DisposeAsync();
        await SeedCopiesAsync(tenant, draft, 3000);

        // The list, the box's invoices and credit notes, and the filtered list.
        Assert.Equal(4, sent.All.Count);
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        // What the planner can do with the index, not what a test-sized table makes cheapest.
        // Random pages at their price on a solid-state disk: a test-sized table is otherwise read through whatever index is smallest.
        await TestDatabase.ExecuteAsync(app, "SET enable_seqscan = off; SET enable_bitmapscan = off; SET random_page_cost = 1", Ct);
        foreach (var (text, parameters) in sent.All)
        {
            await using var explain = new NpgsqlCommand("EXPLAIN " + text, app);
            explain.Parameters.AddRange(parameters);
            var plan = new List<string>();
            await using (var reader = await explain.ExecuteReaderAsync(Ct))
            {
                while (await reader.ReadAsync(Ct))
                {
                    plan.Add(reader.GetString(0));
                }
            }

            Assert.True(
                plan.Any(line => line.Contains("Index Only Scan using ix_invoices_search", StringComparison.Ordinal)),
                text + Environment.NewLine + string.Join(Environment.NewLine, plan));
        }
    }

    private async Task<Company> OpenAsync(string prefix, Action<IServiceCollection>? services = null)
    {
        var handler = new BffHarness(postgres, configureServices: services);
        await handler.InitializeAsync();
        var sales = SalesHarness.OnHost(handler, prefix);
        await sales.InitializeAsync();
        return new Company(handler, sales, ownsHandler: true);
    }

    private static async Task<Company> OpenBesideAsync(Company first, string prefix)
    {
        var sales = SalesHarness.OnHost(first.Handler, prefix);
        await sales.InitializeAsync();
        return new Company(first.Handler, sales, ownsHandler: false);
    }

    /// <summary>Polish tax numbers with a right check digit: two customers of one company cannot share one.</summary>
    private static IEnumerable<string> TaxIds()
    {
        int[] weights = [6, 5, 7, 2, 3, 4, 5, 6, 7];
        for (var start = 500000000; ; start++)
        {
            var digits = start.ToString(CultureInfo.InvariantCulture);
            var check = weights.Select((weight, index) => weight * (digits[index] - '0')).Sum() % 11;
            if (check < 10)
            {
                yield return digits + check.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    private static async Task<(Guid Warehouse, Guid Product)> StockAsync(Company sales)
    {
        var warehouse = await sales.Sales.CreateWarehouseAsync();
        var product = await sales.Sales.CreateProductAsync();
        await sales.Sales.ReceiveAsync(warehouse, product, 100m, 1m);
        return (warehouse, product);
    }

    private static async Task<Guid> ProductAsync(Company company, string code, string name)
    {
        var response = await company.Sales.PostJsonAsync(
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["name"] = name,
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> OrderAsync(Company company, Guid customer, Guid product, Guid? warehouse = null)
    {
        var response = await company.Sales.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = customer,
                orderDate = company.Sales.Today,
                warehouseId = warehouse,
                lines = new[] { new { productId = product, quantity = "1", unitPrice = "10.00", discountPercent = "0" } },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task RenameAsync(Company company, Guid customer, string name)
    {
        var record = await company.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/customer/{customer}", Ct);
        var response = await company.Sales.PutJsonAsync(
            $"/api/metadata/records/customer/{customer}",
            new
            {
                version = record.GetProperty("version").GetInt32(),
                data = new Dictionary<string, object?>
                {
                    ["name"] = name,
                    ["kind"] = "legal",
                    ["country"] = "PL",
                    ["taxId"] = "1111111111",
                    ["isActive"] = true,
                },
            });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<List<Guid>> ListedAsync(HttpClient client, string list, string text)
    {
        var response = await client.GetAsync($"/api/sales/{list}?q={Uri.EscapeDataString(text)}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var rows = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return [.. rows.EnumerateArray().Select(row => row.GetProperty("id").GetGuid())];
    }

    private static async Task<List<Guid>> ItemsAsync(HttpClient client, string path, string text)
    {
        var page = await client.GetFromJsonAsync<JsonElement>(path + Uri.EscapeDataString(text), Ct);
        return [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];
    }

    private static async Task<JsonElement> BoxAsync(HttpClient client, string text)
    {
        var response = await client.GetAsync($"/api/search?q={Uri.EscapeDataString(text)}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static List<Guid> Found(JsonElement box, string kind) =>
    [
        .. box.GetProperty("documents").EnumerateArray()
            .Where(hit => hit.GetProperty("kind").GetString() == kind)
            .Select(hit => hit.GetProperty("id").GetGuid()),
    ];

    private static List<Guid> Hits(JsonElement box, string group) =>
        [.. box.GetProperty(group).EnumerateArray().Select(hit => hit.GetProperty("id").GetGuid())];

    private static List<Guid> Sorted(params Guid[] ids) => Sorted((IEnumerable<Guid>)ids);

    private static List<Guid> Sorted(IEnumerable<Guid> ids) => [.. ids.Order()];

    /// <summary>
    /// Enough invoices and credit notes for a plan to mean something: copies of a draft, written by the owner, then analysed.
    /// </summary>
    private async Task SeedCopiesAsync(TenantId tenant, Guid draft, int copies)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{tenant.Value}', false)", Ct);
        var columns = string.Join(
            ", ",
            await TestDatabase.StringsAsync(
                owner,
                "SELECT quote_ident(column_name) FROM information_schema.columns WHERE table_schema = 'sales' "
                + "AND table_name = 'invoices' AND is_generated = 'NEVER' AND column_name NOT IN ('id', 'kind', 'comment') ORDER BY ordinal_position",
                Ct));
        Assert.Equal(copies, await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO sales.invoices (id, kind, comment, {columns}) "
            // Rows as wide as real ones, which carry the addresses of both parties: an index is only worth reading alone then.
            + $"SELECT gen_random_uuid(), CASE n % 2 WHEN 0 THEN 'credit_note' ELSE kind END, repeat('x', 600), {columns} "
            + $"FROM sales.invoices, generate_series(1, {copies}) AS n WHERE id = '{draft}'",
            Ct));
        // An index-only scan is cheap only for pages marked visible to all, which waits for older transactions to end.
        await Eventually.UntilAsync(
            async token =>
            {
                await TestDatabase.ExecuteAsync(owner, "VACUUM ANALYZE sales.invoices", token);
                return await TestDatabase.CountAsync(
                    owner, "SELECT (relpages - relallvisible)::bigint FROM pg_class WHERE oid = 'sales.invoices'::regclass", token);
            },
            hidden => hidden <= 1,
            "the invoice pages are visible to all",
            Ct,
            interval: TimeSpan.FromMilliseconds(500));
    }

    private sealed class Company(BffHarness handler, SalesHarness sales, bool ownsHandler) : IAsyncDisposable
    {
        private bool _closed;

        public BffHarness Handler => handler;

        public SalesHarness Sales => sales;

        public HttpClient Client => sales.Client;

        public TenantId Tenant => sales.Tenant;

        public Task<Guid> CreateWarehouseAsync(string code) => sales.CreateWarehouseAsync(code);

        public Task<Guid> CreateCustomerAsync(string name, string taxId = "1111111111") => sales.CreateCustomerAsync(name, taxId);

        public Task<Guid> DraftAsync(Guid customer, Guid warehouse, Guid product, decimal quantity, decimal unitPrice) =>
            sales.DraftAsync(customer, warehouse, product, quantity, unitPrice);

        public Task<JsonElement> PostAndReadAsync(Guid invoice) => sales.PostAndReadAsync(invoice);

        public async ValueTask DisposeAsync()
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            await sales.DisposeAsync();
            if (ownsHandler)
            {
                await handler.DisposeAsync();
            }
        }
    }

    /// <summary>The statements that filter the stored search text, with their parameters.</summary>
    private sealed class SearchCommands : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<(string Text, NpgsqlParameter[] Parameters)> _sent = new();

        public ConcurrentQueue<(string Text, NpgsqlParameter[] Parameters)> All => _sent;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("search_number", StringComparison.Ordinal)
                && command.CommandText.Contains(" LIKE ", StringComparison.Ordinal))
            {
                _sent.Enqueue((command.CommandText, [.. command.Parameters.Cast<NpgsqlParameter>().Select(parameter => parameter.Clone())]));
            }

            return ValueTask.FromResult(result);
        }
    }
}
