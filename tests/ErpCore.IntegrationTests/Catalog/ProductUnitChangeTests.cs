using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>A product's unit changes freely until stock or a posted document recorded a quantity of it (GH #938).</summary>
public sealed class ProductUnitChangeTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private BffHarness _bff = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _bff = await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(_bff, "unit-change");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task An_unused_product_and_a_drafted_one_change_their_unit()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var customer = await _sales.CreateCustomerAsync();
        await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);

        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "KGM")).StatusCode);
    }

    [Fact]
    public async Task A_draft_saved_in_the_old_unit_does_not_post_until_it_is_saved_again()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var customer = await _sales.CreateCustomerAsync();
        var draft = await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "KGM")).StatusCode);
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 5m, 10.00m));

        var refused = await _sales.PostJsonAsync($"/api/sales/invoices/{draft}/post", new { });

        Assert.Equal("sales.line_unit_stale", await SalesHarness.CodeOf(refused));

        var saved = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{draft}", Ct);
        var again = await _sales.PutJsonAsync(
            $"/api/sales/invoices/{draft}",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                saleDate = (string?) null,
                warehouseId = warehouse,
                version = saved.GetProperty("version").GetInt32(),
                lines = new[] { new { productId = product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var posted = await _sales.PostAndReadAsync(draft);
        Assert.Equal("KGM", posted.GetProperty("lines").EnumerateArray().Single().GetProperty("unitCode").GetString());
    }

    [Fact]
    public async Task A_draft_whose_products_changed_their_unit_names_every_such_line_at_once()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var first = await _sales.CreateProductAsync("U-1");
        var same = await _sales.CreateProductAsync("U-2");
        var third = await _sales.CreateProductAsync("U-3");
        var draft = await CreatedInvoiceAsync(customer, warehouse, first, same, third);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(first, "KGM")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(third, "LTR")).StatusCode);

        var refused = await _sales.PostJsonAsync($"/api/sales/invoices/{draft}/post", new { });

        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("sales.line_unit_stale", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            [(0, "C62", "KGM"), (2, "C62", "LTR")],
            problem.RootElement.GetProperty("unitLines").EnumerateArray().Select(line => (
                line.GetProperty("line").GetInt32(),
                line.GetProperty("was").GetString()!,
                line.GetProperty("now").GetString()!)));
        Assert.All(
            problem.RootElement.GetProperty("unitLines").EnumerateArray(),
            line => Assert.False(string.IsNullOrEmpty(line.GetProperty("productName").GetString())));
        Assert.Equal(["/lines/0/quantity", "/lines/2/quantity"], Pointers(problem));
    }

    [Fact]
    public async Task An_invoice_with_products_no_longer_active_points_at_every_such_line()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var first = await _sales.CreateProductAsync("R-1");
        var active = await _sales.CreateProductAsync("R-2");
        var third = await _sales.CreateProductAsync("R-3");
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(first, "C62", isActive: false)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(third, "C62", isActive: false)).StatusCode);

        var refused = await CreateInvoiceAsync(customer, warehouse, first, active, third);

        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("sales.product_invalid", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(["/lines/0/productId", "/lines/2/productId"], Pointers(problem));
    }

    [Fact]
    public async Task A_warehouse_code_that_is_taken_names_the_warehouse_on_create_and_on_save()
    {
        var holder = await _sales.CreateWarehouseAsync("MAIN");
        var other = await _sales.CreateWarehouseAsync("SHOP");

        await AssertWarehouseTakenAsync(
            await _sales.PostJsonAsync("/api/inventory/warehouses", new { code = "MAIN", name = "New", isActive = true }), active: true);

        Assert.Equal(
            HttpStatusCode.OK,
            (await _sales.PutJsonAsync($"/api/inventory/warehouses/{holder}", new { code = "MAIN", name = "Warehouse MAIN", isActive = false })).StatusCode);
        await AssertWarehouseTakenAsync(
            await _sales.PutJsonAsync($"/api/inventory/warehouses/{other}", new { code = "MAIN", name = "Shop", isActive = true }), active: false);
    }

    private static async Task AssertWarehouseTakenAsync(HttpResponseMessage refused, bool active)
    {
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.warehouse_code_taken", problem.RootElement.GetProperty("code").GetString());
        var holder = problem.RootElement.GetProperty("holder");
        Assert.Equal("MAIN", holder.GetProperty("code").GetString());
        Assert.Equal("Warehouse MAIN", holder.GetProperty("name").GetString());
        Assert.Equal(active, holder.GetProperty("isActive").GetBoolean());
        Assert.Equal(["/code"], Pointers(problem));
    }

    private static IEnumerable<string> Pointers(JsonDocument problem) =>
        problem.RootElement.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal);

    private async Task<Guid> CreatedInvoiceAsync(Guid customer, Guid warehouse, params Guid[] lines)
    {
        var created = await CreateInvoiceAsync(customer, warehouse, lines);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> CreateInvoiceAsync(Guid customer, Guid warehouse, params Guid[] lines) =>
        _sales.PostJsonAsync(
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                saleDate = (string?) null,
                warehouseId = warehouse,
                lines = lines.Select(product => new { productId = product, quantity = "1", unitPrice = "20.00", discountPercent = "0" }),
            });

    [Fact]
    public async Task A_product_with_a_receipt_keeps_its_unit_and_saves_with_the_same_one()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 1m, 10.00m));

        await AssertRefusedAsync(product);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "C62")).StatusCode);
    }

    [Fact]
    public async Task A_service_on_a_posted_invoice_keeps_its_unit()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var service = await _sales.CreateProductAsync(kind: "service");
        var customer = await _sales.CreateCustomerAsync();
        var invoice = await _sales.DraftAsync(customer, warehouse, service, 1m, 20.00m);
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(invoice));

        await AssertRefusedAsync(service);
    }

    [Fact]
    public async Task A_draft_count_keeps_the_unit_until_its_line_is_removed()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var created = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "2" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var count = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        await AssertRefusedAsync(product);

        var emptied = await _sales.PutJsonAsync($"/api/inventory/counts/{count}/lines", Array.Empty<object>());
        Assert.Equal(HttpStatusCode.OK, emptied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "KGM")).StatusCode);
    }

    [Fact]
    public async Task A_draft_receipt_keeps_the_unit_until_its_line_is_removed()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var created = await _sales.PostJsonAsync(
            "/api/inventory/documents/drafts",
            new { kind = "receipt", warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "2" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        await AssertRefusedAsync(product);
        Assert.Contains("draft goods receipt of 20", await TitleAsync(await SaveAsync(product, "KGM")), StringComparison.Ordinal);

        var emptied = await _sales.PutJsonAsync(
            $"/api/inventory/documents/drafts/{draft}", new { warehouseId = warehouse, version = 1, lines = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, emptied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "KGM")).StatusCode);
    }

    [Fact]
    public async Task An_open_order_keeps_the_unit_until_it_is_deleted()
    {
        var product = await _sales.CreateProductAsync();
        var customer = await _sales.CreateCustomerAsync();
        var created = await _sales.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = customer,
                orderDate = "2026-11-28",
                lines = new[] { new { productId = product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        await AssertRefusedAsync(product);

        using var delete = new HttpRequestMessage(HttpMethod.Delete, $"/api/sales/orders/{order}");
        delete.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_sales.Client));
        var deleted = await _sales.Client.SendAsync(delete, Ct);
        Assert.True(deleted.IsSuccessStatusCode, $"delete answered {(int) deleted.StatusCode}");
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "KGM")).StatusCode);
    }

    [Fact]
    public async Task A_posted_count_with_no_difference_keeps_the_unit()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var created = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "0" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var count = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { })).StatusCode);

        await AssertRefusedAsync(product);
    }

    [Fact]
    public async Task The_refusal_names_every_document_that_holds_the_product_to_who_may_read_it()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        var count = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "0" } } });
        Assert.Equal(HttpStatusCode.Created, count.StatusCode);
        var created = await _sales.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = customer,
                orderDate = "2026-11-28",
                lines = new[] { new { productId = product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var number = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("number").GetString();

        var told = await TitleAsync(await SaveAsync(product, "KGM"));

        Assert.Contains("draft stock count of 20", told, StringComparison.Ordinal);
        Assert.Contains($"open sales order {number}", told, StringComparison.Ordinal);
        Assert.EndsWith("Remove its line there, then change the unit.", told, StringComparison.Ordinal);

        // The screen words the refusal from this list, not from the title.
        var uses = (await (await SaveAsync(product, "KGM")).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("uses");
        Assert.Equal(["count_draft", "order"], uses.EnumerateArray().Select(use => use.GetProperty("kind").GetString()));
        var counted = Assert.Single(uses[0].GetProperty("documents").EnumerateArray());
        Assert.False(string.IsNullOrEmpty(counted.GetProperty("date").GetString()));
        Assert.StartsWith("Warehouse ", counted.GetProperty("warehouse").GetString(), StringComparison.Ordinal);
        Assert.Equal(number, Assert.Single(uses[1].GetProperty("documents").EnumerateArray()).GetProperty("number").GetString());

        using var clerk = await MemberWithAsync(null, "catalog.read", "catalog.write");
        var refused = await SaveAsync(product, "KGM", browser: clerk);
        Assert.DoesNotContain(number!, await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var untold = await TitleAsync(refused);

        Assert.Contains("draft stock count", untold, StringComparison.Ordinal);
        Assert.Contains("open sales order", untold, StringComparison.Ordinal);
        Assert.DoesNotContain("draft stock count of", untold, StringComparison.Ordinal);
        Assert.EndsWith("for those you cannot see, ask someone who can. Then change the unit.", untold, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_draft_transfer_is_named_only_to_who_may_open_it_from_its_source_warehouse()
    {
        var source = await _sales.CreateWarehouseAsync("SRC");
        var target = await _sales.CreateWarehouseAsync("DST");
        var product = await _sales.CreateProductAsync();
        var created = await _sales.PostJsonAsync(
            "/api/inventory/documents/drafts",
            new { kind = "transfer", warehouseId = source, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "2" } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));

        using var sender = await MemberWithAsync(source, "catalog.read", "catalog.write", "inventory.read");
        Assert.Contains("draft transfer of 20", await TitleAsync(await SaveAsync(product, "KGM", browser: sender)), StringComparison.Ordinal);

        using var receiver = await MemberWithAsync(target, "catalog.read", "catalog.write", "inventory.read");
        var refused = await SaveAsync(product, "KGM", browser: receiver);
        Assert.DoesNotContain("Warehouse SRC", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var told = await TitleAsync(refused);
        Assert.Contains("draft transfer", told, StringComparison.Ordinal);
        Assert.DoesNotContain("draft transfer of", told, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("count_draft")]
    [InlineData("receipt_draft")]
    [InlineData("transfer_draft")]
    [InlineData("order")]
    [InlineData("order", false)]
    public async Task A_limited_member_who_sees_one_document_is_told_at_once_that_there_are_others(string kind, bool otherHasWarehouse = true)
    {
        var own = await _sales.CreateWarehouseAsync("OWN");
        var other = await _sales.CreateWarehouseAsync("OTH");
        var product = await _sales.CreateProductAsync();
        var customer = await _sales.CreateCustomerAsync();
        using var member = await MemberWithAsync(own, "catalog.read", "catalog.write", "inventory.read", "sales.read");
        Task<Guid> HoldAsync(Guid? warehouse, Guid target) => kind switch
        {
            "count_draft" => CreatedAsync(
                "/api/inventory/counts", new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "2" } } }),
            "receipt_draft" => CreatedAsync(
                "/api/inventory/documents/drafts",
                new { kind = "receipt", warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "2" } } }),
            "transfer_draft" => CreatedAsync(
                "/api/inventory/documents/drafts",
                new { kind = "transfer", warehouseId = warehouse, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "2" } } }),
            _ => CreatedAsync(
                "/api/sales/orders",
                new
                {
                    customerId = customer,
                    orderDate = "2026-11-28",
                    warehouseId = warehouse,
                    lines = new[] { new { productId = product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
                }),
        };

        await HoldAsync(own, other);
        Assert.EndsWith(
            "Remove its line there, then change the unit.",
            await TitleAsync(await SaveAsync(product, "KGM", browser: member)),
            StringComparison.Ordinal);

        // An order without a warehouse is no limited member's to see either.
        await HoldAsync(otherHasWarehouse ? other : null, own);

        var refused = await SaveAsync(product, "KGM", browser: member);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.DoesNotContain("Warehouse OTH", problem.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.EndsWith(
            "for those you cannot see, ask someone who can. Then change the unit.",
            problem.RootElement.GetProperty("title").GetString(),
            StringComparison.Ordinal);
        var use = Assert.Single(problem.RootElement.GetProperty("uses").EnumerateArray());
        Assert.Equal(kind, use.GetProperty("kind").GetString());
        Assert.Single(use.GetProperty("documents").EnumerateArray());
        Assert.True(use.GetProperty("unseen").GetBoolean());

        // Who sees both is sent to both.
        Assert.EndsWith("Remove its line there, then change the unit.", await TitleAsync(await SaveAsync(product, "KGM")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_document_marked_for_deletion_is_named_as_marked()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        var draft = await CreatedAsync(
            "/api/inventory/documents/drafts",
            new { kind = "receipt", warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "2" } } });
        var order = await CreatedAsync(
            "/api/sales/orders",
            new
            {
                customerId = customer,
                orderDate = "2026-11-28",
                lines = new[] { new { productId = product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.DoesNotContain("marked for deletion", await TitleAsync(await SaveAsync(product, "KGM")), StringComparison.Ordinal);

        foreach (var path in new[] { $"/api/inventory/documents/drafts/{draft}", $"/api/sales/orders/{order}" })
        {
            var marked = await _sales.PostJsonAsync($"{path}/mark-for-deletion", new { });
            Assert.True(marked.IsSuccessStatusCode, await marked.Content.ReadAsStringAsync(Ct));
        }

        Assert.Matches(
            @"draft goods receipt of \S+ \([^()]+, marked for deletion\); open sales order \S+ \(marked for deletion\)\.",
            await TitleAsync(await SaveAsync(product, "KGM")));
    }

    [Fact]
    public async Task Movements_without_a_numbered_document_do_not_crowd_out_the_numbered_ones()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 5m, 10.00m));
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            // Six older movements whose documents have no header, so no number, as a sale's or a count's have none.
            Assert.Equal(6, await TestDatabase.ExecuteAsync(
                owner,
                "INSERT INTO inventory.stock_movements SELECT (jsonb_populate_record(m, jsonb_build_object("
                + "'id', gen_random_uuid(), 'document_id', gen_random_uuid(), 'occurred_at', m.occurred_at - interval '1 day', 'source_key', NULL))).* "
                + $"FROM inventory.stock_movements m CROSS JOIN generate_series(1, 6) WHERE m.product_id = '{product}'",
                Ct));
        }

        var told = await TitleAsync(await SaveAsync(product, "KGM"));

        Assert.Matches("stock document [^ ;]+[.]", told);
    }

    [Fact]
    public async Task A_posted_document_is_named_and_a_new_product_asked_for()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 5m, 10.00m));

        var told = await TitleAsync(await SaveAsync(product, "KGM"));

        Assert.Contains("stock document ", told, StringComparison.Ordinal);
        Assert.EndsWith("create a new product for the new unit.", told, StringComparison.Ordinal);
    }

    private async Task<Guid> CreatedAsync(string path, object body)
    {
        var created = await _sales.PostJsonAsync(path, body);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<string> TitleAsync(HttpResponseMessage refused)
    {
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("catalog.unit_in_use", problem.GetProperty("code").GetString());
        return problem.GetProperty("title").GetString()!;
    }

    /// <summary>A member with these permissions, limited to <paramref name="only"/> when it is given.</summary>
    private async Task<HttpClient> MemberWithAsync(Guid? only, params string[] permissions)
    {
        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{_sales.Tenant.Value}', '{role}')",
                Ct);
            foreach (var permission in permissions)
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'",
                    Ct);
            }
        }

        var email = $"unit-change-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_sales.Client, email, [role])).StatusCode);
        await _bff.AcceptInvitationAsync(email);
        if (only is { } warehouse)
        {
            await LocationScopeSetup.RestrictAsync(_bff, email, warehouse);
        }

        var browser = _bff.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private async Task AssertRefusedAsync(Guid product)
    {
        var refused = await SaveAsync(product, "KGM");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("catalog.unit_in_use", await SalesHarness.CodeOf(refused));
    }

    private async Task<HttpResponseMessage> SaveAsync(Guid product, string unit, bool isActive = true, HttpClient? browser = null)
    {
        var record = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/product/{product}", Ct);
        var data = record.GetProperty("data");
        var saved =
            new
            {
                version = record.GetProperty("version").GetInt32(),
                data = new Dictionary<string, object?>
                {
                    ["code"] = data.GetProperty("code").GetString(),
                    ["name"] = data.GetProperty("name").GetString(),
                    ["kind"] = data.GetProperty("kind").GetString(),
                    ["unit"] = unit,
                    ["vatRate"] = data.GetProperty("vatRate").GetString(),
                    ["isActive"] = isActive,
                },
            };
        var path = $"/api/metadata/records/product/{product}";
        return browser is null ? await _sales.PutJsonAsync(path, saved) : await BffHarness.PutJsonAsync(browser, path, saved);
    }
}
