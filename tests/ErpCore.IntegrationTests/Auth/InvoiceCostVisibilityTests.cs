using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// An invoice shows its <c>cost</c> and the <c>unitCost</c> of its lines only with <c>inventory.cost.read</c> (ERPCO-398). Every route
/// that answers an invoice is called by a member who holds the permission and by members who do not, repeats of a keyed command
/// included. Both sides are asserted, so an answer that lost its cost for everybody fails too. All the places are reported at once.
///
/// The PDF is not read here: it has no cost on it. The ledger screens show their amounts to <c>ledger.read</c> (by decision).
/// </summary>
public sealed class InvoiceCostVisibilityTests(PostgresFixture postgres, PermissionMatrixTests.SharedHost host)
    : IAsyncLifetime, IClassFixture<PermissionMatrixTests.SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Day = "2026-11-28";

    private const string ReceiptPrice = "7.3137";

    /// <summary>Ten are received at <see cref="ReceiptPrice"/>, 73.14 in all, and one is sold.</summary>
    private const decimal UnitCost = 7.314m;

    private const string Cost = "7.31";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Admin => host.Harness.Client;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        // Posting a Polish invoice needs the seller's tax id, which the shared company is signed up without.
        var profile = await BffHarness.PutJsonAsync(
            Admin,
            "/api/identity/company",
            new { name = "Acme", taxId = "1111111111", addressLine1 = "ul. Prosta 1", city = "Warszawa" });
        Assert.Equal(HttpStatusCode.NoContent, profile.StatusCode);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Every_invoice_answer_shows_cost_only_with_the_permission()
    {
        // The documents are dated back and priced by hand, which a seller alone may not do.
        var email = $"seller-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(Admin, email, ["Sales", "Price editor"])).StatusCode);
        var sales = (await LocationScopeSetup.AcceptAsync(host.Harness, email)).Browser;
        var allButCost = await host.MemberWithAllButAsync("inventory.cost.read");
        (string Who, HttpClient Browser, bool SeesCost, bool Credits, bool Exports)[] callers =
        [
            ("Admin", Admin, true, true, true),
            ("Sales", sales, false, host.StarterRoles["Sales"].Contains("sales.credit"), host.StarterRoles["Sales"].Contains("reporting.export")),
            ("every permission but cost", allButCost.Browser, false, true, true),
        ];

        List<string> wrong = [];
        foreach (var caller in callers)
        {
            var (who, browser, seesCost, credits, exports) = caller;
            var warehouse = await WarehouseAsync();
            var product = await ProductAsync();
            var customer = await CustomerAsync();
            await SentAsync(
                Admin,
                HttpMethod.Post,
                "/api/inventory/receipts",
                new { warehouseId = warehouse, documentDate = "2026-01-01", lines = new[] { new { productId = product, quantity = "10", unitCost = ReceiptPrice } } });

            object[] lines = [new { productId = product, quantity = "1", unitPrice = "50.00", discountPercent = "0" }];
            var invoiceBody = new { customerId = customer, issueDate = Day, warehouseId = warehouse, lines };

            void Check(string surface, JsonElement invoice, bool posted)
            {
                var cost = invoice.TryGetProperty("cost", out var held) ? held.GetString() : null;
                // Compared as numbers: the same unit cost comes with three or four decimals, by the answer.
                var unitCosts = string.Join(",", invoice.GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("unitCost").GetString() is { } text
                    ? decimal.Parse(text, CultureInfo.InvariantCulture).ToString("0.0000", CultureInfo.InvariantCulture)
                    : "none"));
                var expected = (seesCost ? (posted ? Cost : "0.00") : null, seesCost && posted ? UnitCost.ToString("0.0000", CultureInfo.InvariantCulture) : "none");
                if ((cost, unitCosts) != expected)
                {
                    wrong.Add($"{who}, {surface}: cost {cost ?? "absent"}, unitCost {unitCosts}");
                }
            }

            // A draft: created with a key, repeated, created without one, changed, marked and unmarked.
            var draftKey = Key();
            var (draft, _) = await SentAsync(browser, HttpMethod.Post, "/api/sales/invoices", invoiceBody, draftKey);
            var (draftAgain, replayed) = await SentAsync(browser, HttpMethod.Post, "/api/sales/invoices", invoiceBody, draftKey);
            Assert.True(replayed, "the second create was not a replay");
            var (unkeyed, _) = await SentAsync(browser, HttpMethod.Post, "/api/sales/invoices", invoiceBody);
            Check("create", draft, posted: false);
            Check("create, repeat", draftAgain, posted: false);
            Check("create, no key", unkeyed, posted: false);
            var id = draft.GetProperty("id").GetGuid();
            var path = $"/api/sales/invoices/{id}";
            var (changed, _) = await SentAsync(
                browser,
                HttpMethod.Put,
                path,
                new { customerId = customer, issueDate = Day, warehouseId = warehouse, lines, version = draft.GetProperty("version").GetInt32() });
            Check("update", changed, posted: false);
            Check("mark for deletion", (await SentAsync(browser, HttpMethod.Post, $"{path}/mark-for-deletion", new { })).Body, posted: false);
            Check("unmark", (await SentAsync(browser, HttpMethod.Post, $"{path}/unmark-for-deletion", new { })).Body, posted: false);

            // Posting it, and the same key again.
            var postKey = Key();
            Check("post", (await SentAsync(browser, HttpMethod.Post, $"{path}/post", new { }, postKey)).Body, posted: true);
            var (postedAgain, postReplayed) = await SentAsync(browser, HttpMethod.Post, $"{path}/post", new { }, postKey);
            Assert.True(postReplayed, "the second post was not a replay");
            Check("post, repeat", postedAgain, posted: true);
            var (read, _) = await SentAsync(browser, HttpMethod.Get, path);
            Check("read", read, posted: true);

            // A credit note; a caller who may not give one still reads it.
            var creditKey = Key();
            var creditBody = new
            {
                issueDate = Day,
                lines = new[] { new { invoiceLineId = read.GetProperty("lines")[0].GetProperty("id").GetGuid(), quantity = "1" } },
            };
            var creditor = credits ? browser : Admin;
            var (note, _) = await SentAsync(creditor, HttpMethod.Post, $"{path}/credit-notes", creditBody, creditKey);
            var notePath = $"/api/sales/invoices/{note.GetProperty("id").GetGuid()}";
            if (credits)
            {
                Check("credit note", note, posted: false);
                Check("credit note, repeat", (await SentAsync(browser, HttpMethod.Post, $"{path}/credit-notes", creditBody, creditKey)).Body, posted: false);
                Check("credit note, post", (await SentAsync(browser, HttpMethod.Post, $"{notePath}/post", new { })).Body, posted: true);
            }
            else
            {
                await SentAsync(Admin, HttpMethod.Post, $"{notePath}/post", new { });
            }

            Check("credit note, read", (await SentAsync(browser, HttpMethod.Get, notePath)).Body, posted: true);

            // An order turned into an invoice.
            var (order, _) = await SentAsync(
                browser,
                HttpMethod.Post,
                "/api/sales/orders",
                new { customerId = customer, orderDate = Day, warehouseId = warehouse, lines });
            var (fromOrder, _) = await SentAsync(
                browser,
                HttpMethod.Post,
                $"/api/sales/orders/{order.GetProperty("id").GetGuid()}/invoice",
                new { issueDate = Day });
            Check("invoice from order", fromOrder, posted: false);

            var (list, _) = await SentAsync(browser, HttpMethod.Get, $"/api/sales/invoices?customerId={customer}&status=posted");
            Assert.Equal(2, list.GetArrayLength());
            foreach (var listed in list.EnumerateArray())
            {
                Check("list", listed, posted: true);
            }

            if (exports)
            {
                // The export has no cost column for anybody.
                var csv = await browser.GetStringAsync($"/api/sales/invoices/export?customerId={customer}&format=csv", Ct);
                if (csv.Contains("Cost", StringComparison.OrdinalIgnoreCase) || csv.Contains(Cost, StringComparison.Ordinal))
                {
                    wrong.Add($"{who}, export: shows a cost");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    private static string Key() => Guid.NewGuid().ToString("N");

    /// <summary>Sends the call, requires success, and answers the body with whether it was a replay of a key.</summary>
    private static async Task<(JsonElement Body, bool Replayed)> SentAsync(
        HttpClient browser,
        HttpMethod method,
        string path,
        object? body = null,
        string? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
            request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(browser));
        }

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        using var response = await browser.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode} {text}");
        return (JsonSerializer.Deserialize<JsonElement>(text), response.Headers.Contains("Idempotent-Replay"));
    }

    private async Task<Guid> WarehouseAsync()
    {
        var code = $"W{Guid.NewGuid():N}"[..12];
        return await CreatedAsync("/api/inventory/warehouses", new { code, name = code, isActive = true });
    }

    private async Task<Guid> ProductAsync()
    {
        var data = new Dictionary<string, object?>
        {
            ["code"] = $"P{Guid.NewGuid():N}"[..12],
            ["name"] = "Widget",
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = "23",
            ["isActive"] = true,
        };
        return await CreatedAsync("/api/metadata/records/product", new { data });
    }

    private async Task<Guid> CustomerAsync()
    {
        // A tax id is unique in a company, so the customers go without one.
        var data = new Dictionary<string, object?> { ["name"] = "Buyer", ["kind"] = "individual", ["country"] = "PL" };
        return await CreatedAsync("/api/metadata/records/customer", new { data });
    }

    private async Task<Guid> CreatedAsync(string path, object body) =>
        (await SentAsync(Admin, HttpMethod.Post, path, body)).Body.GetProperty("id").GetGuid();
}
