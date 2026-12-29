using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// POST /api/sales/invoices/preview prices a create body without saving it: its figures equal the draft that create stores and the
/// invoice that posting fixes, under both rounding modes (per-rate totals in Poland, per line in Azerbaijan), and it writes nothing.
/// </summary>
public sealed class InvoicePreviewTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "preview");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_preview_equals_the_draft_and_the_posted_invoice_with_per_rate_totals()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var standard = await _sales.CreateProductAsync("P-23", vatRate: "23");
        var reduced = await _sales.CreateProductAsync("P-8", vatRate: "8");
        await _sales.ReceiveAsync(warehouse, standard, 100m, 0.10m);
        await _sales.ReceiveAsync(warehouse, reduced, 100m, 0.10m);

        // Three lines of 0.15 at 23 %: 0.0345 VAT each rounds to 0.03 per line, but the rate total 0.1035 rounds once to 0.10.
        await AssertPreviewEqualsDocumentAsync(_sales, Body(customer, warehouse, [
            (standard, "1", "0.15", "0"),
            (standard, "1", "0.15", "0"),
            (standard, "1", "0.15", "0"),
            (standard, "3", "10.01", "12.5"),
            (reduced, "7", "1.05", "3"),
        ]));
    }

    [Fact]
    public async Task The_preview_equals_the_draft_and_the_posted_invoice_with_per_line_rounding()
    {
        var az = SalesHarness.OnHost(_sales.Handler, "preview-az", country: "AZ", currency: "AZN", taxId: "1400057421");
        await az.InitializeAsync();
        try
        {
            var warehouse = await az.CreateWarehouseAsync();
            var customer = await az.CreateCustomerAsync();
            var product = await az.CreateProductAsync("A-18", vatRate: "18");
            await az.ReceiveAsync(warehouse, product, 100m, 0.10m);

            var preview = await AssertPreviewEqualsDocumentAsync(az, Body(customer, warehouse, [
                (product, "1", "0.25", "0"),
                (product, "1", "0.25", "0"),
                (product, "2", "3.33", "7.5"),
            ]));
            Assert.Equal("AZN", preview.GetProperty("currency").GetString());
        }
        finally
        {
            await az.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_preview_needs_no_customer_or_warehouse_and_writes_nothing()
    {
        var product = await _sales.CreateProductAsync("P-ONLY");
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var key = Guid.NewGuid().ToString();
        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = key };
        var before = await InvoiceRowsAsync();

        foreach (var (buyer, from) in new[] { (customer, warehouse), (Guid.Empty, Guid.Empty) })
        {
            var preview = await BffHarness.PostJsonAsync(
                _sales.Client,
                "/api/sales/invoices/preview",
                Body(buyer, from, [(product, "2", "10.00", "0")]),
                headers);

            Assert.True(preview.StatusCode == HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(Ct));
            var body = await preview.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(20.00m, SalesHarness.Amount(body.GetProperty("net")));
            Assert.Equal(4.60m, SalesHarness.Amount(body.GetProperty("vat")));
            Assert.Equal(24.60m, SalesHarness.Amount(body.GetProperty("gross")));
            Assert.Equal(before, await InvoiceRowsAsync());
        }

        // The key was not spent: a create under it is a first answer, not a replay of the preview.
        var created = await BffHarness.PostJsonAsync(
            _sales.Client,
            "/api/sales/invoices",
            Body(customer, warehouse, [(product, "2", "10.00", "0")]),
            headers);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False(created.Headers.TryGetValues("Idempotent-Replay", out _));
    }

    [Fact]
    public async Task A_preview_refuses_an_unknown_inactive_or_foreign_product_with_the_line_pointer()
    {
        var product = await _sales.CreateProductAsync("P-OK");
        var inactive = await _sales.CreateProductAsync("P-OLD");
        var record = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/product/{inactive}", Ct);
        var archived = await _sales.PutJsonAsync(
            $"/api/metadata/records/product/{inactive}",
            new
            {
                version = record.GetProperty("version").GetInt32(),
                data = new Dictionary<string, object?>
                {
                    ["code"] = "P-OLD",
                    ["name"] = "Widget",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = false,
                },
            });
        Assert.True(archived.StatusCode == HttpStatusCode.OK, await archived.Content.ReadAsStringAsync(Ct));

        var other = SalesHarness.OnHost(_sales.Handler, "preview-other");
        await other.InitializeAsync();
        Guid foreign;
        try
        {
            foreign = await other.CreateProductAsync("P-THEIRS");
        }
        finally
        {
            await other.DisposeAsync();
        }

        foreach (var refused in new[] { Guid.NewGuid(), inactive, foreign })
        {
            var response = await _sales.PostJsonAsync(
                "/api/sales/invoices/preview",
                Body(Guid.Empty, Guid.Empty, [(product, "1", "1.00", "0"), (refused, "1", "1.00", "0")]));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.Equal("sales.product_invalid", problem.RootElement.GetProperty("code").GetString());
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/lines/1/productId", out _));
        }

        var noLines = await _sales.PostJsonAsync("/api/sales/invoices/preview", Body(Guid.Empty, Guid.Empty, []));
        Assert.Equal("sales.lines_invalid", await SalesHarness.CodeOf(noLines));
        var noDate = await _sales.PostJsonAsync(
            "/api/sales/invoices/preview",
            new { lines = new[] { new { productId = product, quantity = "1", unitPrice = "1.00", discountPercent = "0" } } });
        Assert.Equal(HttpStatusCode.BadRequest, noDate.StatusCode);
    }

    [Fact]
    public async Task A_body_over_500_lines_is_refused_before_any_product_is_looked_up()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync("P-LONG");
        var draft = await _sales.DraftAsync(customer, warehouse, product, 1m, 1m);

        // No line names a product of the company, so an answer about the number of lines came before any look-up.
        object Long(int count) => Body(
            customer, warehouse, [.. Enumerable.Range(0, count).Select(_ => (Guid.NewGuid(), "1", "1.00", "0"))]);

        foreach (var response in new[]
        {
            await _sales.PostJsonAsync("/api/sales/invoices", Long(501)),
            await _sales.PostJsonAsync("/api/sales/invoices/preview", Long(501)),
            await _sales.PostJsonAsync("/api/sales/invoices/stock-check", Long(501)),
            await _sales.PutJsonAsync($"/api/sales/invoices/{draft}", Long(501)),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.Equal("sales.too_many_lines", problem.RootElement.GetProperty("code").GetString());
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/lines", out _));
        }

        // 500 lines are still looked at one by one.
        var atTheLimit = await _sales.PostJsonAsync("/api/sales/invoices/stock-check", Long(500));
        Assert.Equal("sales.product_invalid", await SalesHarness.CodeOf(atTheLimit));
    }

    [Fact]
    public async Task A_member_without_sales_write_gets_403()
    {
        var product = await _sales.CreateProductAsync("P-403");
        var email = $"warehouse-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _sales.Handler.InviteAsync(email, ["Warehouse"])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(email);
        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);

        var response = await BffHarness.PostJsonAsync(
            browser,
            "/api/sales/invoices/preview",
            Body(Guid.Empty, Guid.Empty, [(product, "1", "1.00", "0")]));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static object Body(Guid customer, Guid warehouse, (Guid Product, string Quantity, string Price, string Discount)[] lines) =>
        new
        {
            customerId = customer,
            issueDate = "2026-11-28",
            warehouseId = warehouse,
            lines = lines.Select(line => new
            {
                productId = line.Product,
                quantity = line.Quantity,
                unitPrice = line.Price,
                discountPercent = line.Discount,
            }).ToArray(),
        };

    /// <summary>Previews the body, creates it, posts it, and asserts all three carry the same money per line and in total.</summary>
    private static async Task<JsonElement> AssertPreviewEqualsDocumentAsync(SalesHarness sales, object body)
    {
        var previewed = await sales.PostJsonAsync("/api/sales/invoices/preview", body);
        Assert.True(previewed.StatusCode == HttpStatusCode.OK, await previewed.Content.ReadAsStringAsync(Ct));
        var preview = await previewed.Content.ReadFromJsonAsync<JsonElement>(Ct);

        var created = await sales.PostJsonAsync("/api/sales/invoices", body);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var draft = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        AssertSameMoney(preview, draft);

        var posted = await sales.PostAndReadAsync(draft.GetProperty("id").GetGuid());
        AssertSameMoney(preview, posted);

        // The per-rate totals add up to the document's totals.
        var rates = preview.GetProperty("rates").EnumerateArray().ToList();
        Assert.Equal(SalesHarness.Amount(preview.GetProperty("net")), rates.Sum(rate => SalesHarness.Amount(rate.GetProperty("net"))));
        Assert.Equal(SalesHarness.Amount(preview.GetProperty("vat")), rates.Sum(rate => SalesHarness.Amount(rate.GetProperty("vat"))));
        Assert.Equal(SalesHarness.Amount(preview.GetProperty("gross")), rates.Sum(rate => SalesHarness.Amount(rate.GetProperty("gross"))));

        // Each rate row belongs to its own lines: one row per rate code the lines use, its net is the sum of those lines' nets,
        // and its gross is its net plus its VAT.
        var lines = preview.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(
            lines.Select(line => line.GetProperty("vatRateCode").GetString()).Distinct().Order(),
            rates.Select(rate => rate.GetProperty("rateCode").GetString()).Order());
        foreach (var rate in rates)
        {
            var code = rate.GetProperty("rateCode").GetString();
            Assert.Equal(
                lines.Where(line => line.GetProperty("vatRateCode").GetString() == code).Sum(line => SalesHarness.Amount(line.GetProperty("net"))),
                SalesHarness.Amount(rate.GetProperty("net")));
            Assert.Equal(
                SalesHarness.Amount(rate.GetProperty("net")) + SalesHarness.Amount(rate.GetProperty("vat")),
                SalesHarness.Amount(rate.GetProperty("gross")));
        }
        return preview;
    }

    private static void AssertSameMoney(JsonElement preview, JsonElement document)
    {
        foreach (var total in new[] { "net", "vat", "gross" })
        {
            Assert.Equal(SalesHarness.Amount(document.GetProperty(total)), SalesHarness.Amount(preview.GetProperty(total)));
        }

        var expected = document.GetProperty("lines").EnumerateArray().ToList();
        var actual = preview.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(expected.Count, actual.Count);
        for (var index = 0; index < expected.Count; index++)
        {
            Assert.Equal(expected[index].GetProperty("productId").GetGuid(), actual[index].GetProperty("productId").GetGuid());
            foreach (var amount in new[] { "net", "vat", "gross" })
            {
                Assert.Equal(SalesHarness.Amount(expected[index].GetProperty(amount)), SalesHarness.Amount(actual[index].GetProperty(amount)));
            }
        }
    }

    private async Task<long> InvoiceRowsAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT ((SELECT count(*) FROM sales.invoices WHERE tenant_id = '{_sales.Tenant.Value}') "
                + $"+ (SELECT coalesce(sum(last_value), 0) FROM numbering.number_series WHERE tenant_id = '{_sales.Tenant.Value}'))::bigint",
            Ct);
    }
}
