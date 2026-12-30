using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Identity;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The company's payment term (GH #74): an invoice that states no due date is due that many days after its issue date, on screen and
/// on the paper; without a setting it is 14 days, as before. The permission itself is held by <see cref="PermissionMatrixTests"/>.
/// </summary>
public sealed class PaymentTermTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string TermPath = "/api/identity/company/payment-term";

    private const string Issued = "2026-11-28";

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData(null, "2026-12-12")]
    [InlineData(0, Issued)]
    [InlineData(30, "2026-12-28")]
    [InlineData(365, "2027-11-28")]
    public async Task An_invoice_without_a_due_date_takes_the_companys_term(int? days, string due)
    {
        await using var company = await CompanyAsync();
        await using var neighbour = await CompanyAsync();
        if (days is not null)
        {
            await SetAsync(company, days);
        }

        var goods = await GoodsAsync(company);
        var theirs = await GoodsAsync(neighbour);

        Assert.Equal(days, await TermAsync(company));
        Assert.Equal(due, Due(await DraftAsync(company, goods)));
        Assert.Null(await TermAsync(neighbour));
        Assert.Equal("2026-12-12", Due(await DraftAsync(neighbour, theirs)));
    }

    [Fact]
    public async Task The_term_is_printed_on_the_issued_invoice()
    {
        await using var company = await CompanyAsync();
        await SetAsync(company, 30);
        var goods = await GoodsAsync(company);
        await company.ReceiveAsync(goods.Warehouse, goods.Product, 5m, 10m);
        var invoice = Id(await DraftAsync(company, goods));
        await company.PostAndReadAsync(invoice);

        var response = await company.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(await response.Content.ReadAsByteArrayAsync(Ct));
        var text = string.Join(' ', pdf.GetPages().SelectMany(page => page.GetWords()).Select(word => word.Text));
        Assert.Contains("28.12.2026", text, StringComparison.Ordinal);
        Assert.DoesNotContain("12.12.2026", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stated_date_wins_and_a_saved_draft_keeps_its_date_until_it_is_saved_without_one()
    {
        await using var company = await CompanyAsync();
        var goods = await GoodsAsync(company);
        var draft = await DraftAsync(company, goods);
        await SetAsync(company, 30);

        Assert.Equal("2026-12-05", Due(await DraftAsync(company, goods, dueDate: "2026-12-05")));
        Assert.Equal("2026-12-12", Due(await ReadAsync(company, Id(draft))));

        // The screen sends the date back, so an edit of something else leaves it.
        draft = await SaveAsync(company, goods, draft, dueDate: "2026-12-12");
        Assert.Equal("2026-12-12", Due(draft));
        draft = await SaveAsync(company, goods, draft, dueDate: null);
        Assert.Equal("2026-12-28", Due(draft));
    }

    [Fact]
    public async Task A_credit_note_stays_at_fourteen_days()
    {
        await using var company = await CompanyAsync();
        await SetAsync(company, 30);
        var goods = await GoodsAsync(company);
        await company.ReceiveAsync(goods.Warehouse, goods.Product, 5m, 10m);
        var invoice = Id(await DraftAsync(company, goods));
        var line = (await company.PostAndReadAsync(invoice)).GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        var created = await company.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = Issued, lines = new[] { new { invoiceLineId = line, quantity = "1" } } });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("2026-12-12", Due(await created.Content.ReadFromJsonAsync<JsonElement>(Ct)));
    }

    [Fact]
    public async Task A_term_outside_the_bounds_or_not_sent_is_refused_and_changes_nothing()
    {
        await using var company = await CompanyAsync();
        await SetAsync(company, 30);

        foreach (var body in new object[]
        {
            new { days = -1 },
            new { days = 366 },
            new { days = 7.5m },
            new { days = 3_000_000_000L },
            new { days = "30" },
            new { days = true },
            new { },
            new[] { 30 },
        })
        {
            var refused = await company.PutJsonAsync(TermPath, body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("identity.payment_term_invalid", await SalesHarness.CodeOf(refused));
        }

        Assert.Equal(30, await TermAsync(company));
    }

    [Fact]
    public async Task Setting_changing_and_clearing_the_term_are_audited_with_the_old_and_new_value()
    {
        await using var company = await CompanyAsync();
        await SetAsync(company, 30);
        await SetAsync(company, 0);
        await SetAsync(company, null);

        Assert.Null(await TermAsync(company));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var rows = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE entity_type = 'identity.company' AND action = 'term_updated' AND tenant_id = '{company.Tenant.Value}'",
            Ct);
        Assert.Equal(["0|", "30|0", "|30"], rows.Select(Change).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(366)]
    public async Task The_database_refuses_a_term_outside_the_bounds_written_past_the_service(int days)
    {
        await using var company = await CompanyAsync();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE identity.tenants SET default_payment_term_days = {days} WHERE id = '{company.Tenant.Value}'",
            Ct));

        Assert.Equal("ck_tenants_default_payment_term_days", refused.ConstraintName);
    }

    private async Task<SalesHarness> CompanyAsync()
    {
        var company = SalesHarness.OnHost(_harness, "payment-term");
        await company.InitializeAsync();
        return company;
    }

    private static async Task<Goods> GoodsAsync(SalesHarness company) =>
        new(await company.CreateWarehouseAsync(), await company.CreateCustomerAsync(), await company.CreateProductAsync());

    private static async Task SetAsync(SalesHarness company, int? days)
    {
        var response = await company.PutJsonAsync(TermPath, new { days });
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<int?> TermAsync(SalesHarness company)
    {
        var days = (await company.Client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct)).GetProperty("paymentTermDays");
        return days.ValueKind == JsonValueKind.Null ? null : days.GetInt32();
    }

    private static async Task<JsonElement> DraftAsync(SalesHarness company, Goods goods, string? dueDate = null) =>
        await ReadAsync(await company.PostJsonAsync("/api/sales/invoices", Body(goods, dueDate, version: null)), HttpStatusCode.Created);

    private static async Task<JsonElement> SaveAsync(SalesHarness company, Goods goods, JsonElement draft, string? dueDate) =>
        await ReadAsync(
            await company.PutJsonAsync($"/api/sales/invoices/{Id(draft)}", Body(goods, dueDate, draft.GetProperty("version").GetInt32())),
            HttpStatusCode.OK);

    private static object Body(Goods goods, string? dueDate, int? version) => new
    {
        customerId = goods.Customer,
        warehouseId = goods.Warehouse,
        issueDate = Issued,
        dueDate,
        version,
        lines = new[] { new { productId = goods.Product, quantity = "1", unitPrice = "20.00", discountPercent = "0" } },
    };

    private static async Task<JsonElement> ReadAsync(SalesHarness company, Guid invoice) =>
        await company.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.True(response.StatusCode == expected, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static Guid Id(JsonElement invoice) => invoice.GetProperty("id").GetGuid();

    private static string? Due(JsonElement invoice) => invoice.GetProperty("dueDate").GetString();

    /// <summary>One audit row's "old|new", with nothing for a term that was not set.</summary>
    private static string Change(string changes)
    {
        using var json = JsonDocument.Parse(changes);
        var change = json.RootElement.EnumerateArray().Single(item => item.GetProperty("field").GetString() == "defaultPaymentTermDays");
        static string? Value(JsonElement change, string name) => change.TryGetProperty(name, out var value) ? value.GetString() : null;
        return $"{Value(change, "old")}|{Value(change, "new")}";
    }

    private sealed record Goods(Guid Warehouse, Guid Customer, Guid Product);
}
