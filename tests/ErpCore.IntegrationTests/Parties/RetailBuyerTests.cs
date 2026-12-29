using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Metadata;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;
using Wolverine.Tracking;

namespace ErpCore.IntegrationTests.Parties;

/// <summary>
/// The retail buyer of a shop (ERPCO-512): one customer record per company and warehouse, made and switched through
/// <c>/api/parties/retail-buyers</c>, refused by every other write route, and renamed with its warehouse.
/// </summary>
public sealed class RetailBuyerTests(PostgresFixture postgres, SharedHost host) : IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Route = "/api/parties/retail-buyers";

    private const string Protected = "parties.retail_buyer_protected";

    private const string WarehouseInvalid = "parties.retail_buyer_warehouse_invalid";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_warehouse_has_one_retail_buyer_and_the_database_refuses_a_second()
    {
        await using var company = await CompanyAsync();
        await using var other = await CompanyAsync();
        var first = await company.CreateWarehouseAsync("SHOPA");
        var second = await company.CreateWarehouseAsync("SHOPB");

        var buyer = await OfferAsync(company, first);
        var another = await OfferAsync(company, second);
        var foreign = await OfferAsync(other, await other.CreateWarehouseAsync("SHOPA"));

        Assert.Equal(3, new[] { buyer, another, foreign }.Distinct().Count());
        var twice = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            $"""
             INSERT INTO parties.parties
                    (id, tenant_id, kind, is_customer, is_supplier, name, country, custom, version, created_at, updated_at, is_active,
                     retail_warehouse_id)
             SELECT '{Guid.NewGuid()}', tenant_id, kind, is_customer, is_supplier, name, country, custom, version, created_at, updated_at,
                    is_active, retail_warehouse_id
               FROM parties.parties WHERE id = '{buyer}'
             """));
        Assert.Equal((PostgresErrorCodes.UniqueViolation, "ux_parties_tenant_retail_warehouse"), (twice.SqlState, twice.ConstraintName));
        var notCustomer = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync($"UPDATE parties.parties SET is_customer = false, is_supplier = true WHERE id = '{buyer}'"));
        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_parties_retail_buyer_is_customer"), (notCustomer.SqlState, notCustomer.ConstraintName));
    }

    [Fact]
    public async Task The_buyer_is_made_on_the_first_offer_and_switched_off_and_on_without_a_second_record()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        Assert.Empty(await ListAsync(company));

        var nothing = await company.PutJsonAsync($"{Route}/{shop}", new { offered = false });
        Assert.Equal(HttpStatusCode.NoContent, nothing.StatusCode);
        Assert.Empty(await ListAsync(company));

        var buyer = await OfferAsync(company, shop);
        var listed = Assert.Single(await ListAsync(company));
        Assert.Equal((buyer, "Klient detaliczny, Warehouse SHOP", shop, true), Read(listed));
        var data = (await RecordAsync(company, buyer)).GetProperty("data");
        Assert.Equal("individual", data.GetProperty("kind").GetString());
        Assert.Equal("PL", data.GetProperty("country").GetString());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("taxId").ValueKind);
        Assert.True(data.GetProperty("isActive").GetBoolean());

        var off = await company.PutJsonAsync($"{Route}/{shop}", new { offered = false });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal((buyer, "Klient detaliczny, Warehouse SHOP", shop, false), Read(await off.Content.ReadFromJsonAsync<JsonElement>(Ct)));
        Assert.False((await RecordAsync(company, buyer)).GetProperty("data").GetProperty("isActive").GetBoolean());
        Assert.Equal(buyer, await OfferAsync(company, shop));
        Assert.True(Read(Assert.Single(await ListAsync(company))).Offered);

        var unsaid = await company.PutJsonAsync($"{Route}/{shop}", new { });
        Assert.Equal(HttpStatusCode.BadRequest, unsaid.StatusCode);
        Assert.True(Read(Assert.Single(await ListAsync(company))).Offered);
    }

    [Fact]
    public async Task The_name_is_in_the_companys_language_and_a_long_shop_name_is_cut_to_fit()
    {
        await using var company = await CompanyAsync("AZ", "AZN", "1234567890");
        var longName = new string('a', 190);
        var shop = await LocationScopeSetup.CreatedAsync(
            company.Client, "/api/inventory/warehouses", new { code = "LONG", name = longName, isActive = true });

        await OfferAsync(company, shop);

        var name = Read(Assert.Single(await ListAsync(company))).Name;
        Assert.Equal(("Pərakəndə alıcı, " + longName)[..200], name);
    }

    [Fact]
    public async Task Only_a_company_manager_sets_it_and_only_for_an_active_warehouse_of_the_company()
    {
        await using var company = await CompanyAsync();
        await using var other = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        var closed = await company.CreateWarehouseAsync("OLD");
        var deactivated = await company.PutJsonAsync($"/api/inventory/warehouses/{closed}", new { code = "OLD", name = "Old", isActive = false });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        var buyer = await OfferAsync(company, shop);

        var email = $"retail-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, ["Sales"])).StatusCode);
        await company.Handler.AcceptInvitationAsync(company.Client, email);
        var seller = company.Handler.NewBrowser();
        await BffHarness.LoginAsync(seller, email);
        var forbidden = await BffHarness.PutJsonAsync(seller, $"{Route}/{shop}", new { offered = false });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        foreach (var warehouse in new[] { Guid.NewGuid(), closed })
        {
            foreach (var offered in new[] { true, false })
            {
                var refused = await company.PutJsonAsync($"{Route}/{warehouse}", new { offered });
                Assert.Equal((HttpStatusCode.BadRequest, WarehouseInvalid), (refused.StatusCode, await SalesHarness.CodeOf(refused)));
            }
        }

        Assert.Empty(await ListAsync(other));
        var stolen = await other.PutJsonAsync($"{Route}/{shop}", new { offered = false });
        Assert.Equal((HttpStatusCode.BadRequest, WarehouseInvalid), (stolen.StatusCode, await SalesHarness.CodeOf(stolen)));
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync($"/api/parties/{buyer}", Ct)).StatusCode);
        Assert.Equal((buyer, "Klient detaliczny, Warehouse SHOP", shop, true), Read(Assert.Single(await ListAsync(company))));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM parties.parties WHERE tenant_id = '{company.Tenant.Value}'"));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM parties.parties WHERE tenant_id = '{other.Tenant.Value}'"));
    }

    [Fact]
    public async Task Two_offers_of_one_shop_at_once_make_one_record()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");

        // Both requests have looked for the record and found none before either may insert it.
        var answers = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString,
            "parties.parties",
            Ct,
            () => company.PutJsonAsync($"{Route}/{shop}", new { offered = true }),
            () => company.PutJsonAsync($"{Route}/{shop}", new { offered = true }));

        var ids = new List<Guid>();
        foreach (var answer in answers)
        {
            Assert.True(answer.StatusCode == HttpStatusCode.OK, await answer.Content.ReadAsStringAsync(Ct));
            ids.Add((await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
        }

        Assert.Equal(ids[0], ids[1]);
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM parties.parties WHERE tenant_id = '{company.Tenant.Value}'"));
    }

    [Theory]
    [InlineData("update")]
    [InlineData("supplier role")]
    [InlineData("address add")]
    [InlineData("address change")]
    [InlineData("address delete")]
    [InlineData("contact add")]
    [InlineData("contact change")]
    [InlineData("contact delete")]
    [InlineData("group assignment")]
    public async Task No_other_route_changes_the_buyer(string route)
    {
        await using var company = await CompanyAsync();
        var buyer = await OfferAsync(company, await company.CreateWarehouseAsync("SHOP"));
        var ordinary = await company.CreateCustomerAsync();

        // The buyer cannot get an address or a contact through the API, so the routes that change one are given a row of their own.
        var child = Guid.NewGuid();
        await ExecuteAsync(
            $"""
             INSERT INTO parties.party_addresses (id, tenant_id, party_id, kind, line1, city, postal_code, country, is_primary)
             VALUES ('{child}', '{company.Tenant.Value}', '{buyer}', 'delivery', 'Line', 'Town', '00-001', 'PL', false)
             """);
        await ExecuteAsync(
            $"INSERT INTO parties.party_contacts (id, tenant_id, party_id, name) VALUES ('{child}', '{company.Tenant.Value}', '{buyer}', 'Ann')");
        var group = await LocationScopeSetup.CreatedAsync(company.Client, "/api/parties/groups", new { name = "Regulars" });
        var before = await RowsAsync(buyer, ordinary);

        var address = new { kind = "delivery", line1 = "Other", city = "Town", postalCode = "00-002", country = "PL", isPrimary = false };
        var contact = new { name = "Bob" };
        var answer = route switch
        {
            "update" => await company.PutJsonAsync(
                $"/api/metadata/records/customer/{buyer}",
                new
                {
                    version = (await RecordAsync(company, buyer)).GetProperty("version").GetInt32(),
                    data = new { name = "Other", kind = "individual", country = "PL", isActive = false },
                }),
            "supplier role" => await company.PostJsonAsync($"/api/parties/{buyer}/roles", new { role = "supplier" }),
            "address add" => await company.PostJsonAsync($"/api/parties/{buyer}/addresses", address),
            "address change" => await company.PutJsonAsync($"/api/parties/{buyer}/addresses/{child}", address),
            "address delete" => await DeleteAsync(company, $"/api/parties/{buyer}/addresses/{child}"),
            "contact add" => await company.PostJsonAsync($"/api/parties/{buyer}/contacts", contact),
            "contact change" => await company.PutJsonAsync($"/api/parties/{buyer}/contacts/{child}", contact),
            "contact delete" => await DeleteAsync(company, $"/api/parties/{buyer}/contacts/{child}"),
            "group assignment" => await company.PostJsonAsync("/api/parties/groups/assign", new { partyIds = new[] { ordinary, buyer }, groupId = group }),
            _ => throw new ArgumentOutOfRangeException(nameof(route)),
        };

        Assert.True(answer.StatusCode == HttpStatusCode.BadRequest, $"{(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync(Ct)}");
        Assert.Equal(Protected, await SalesHarness.CodeOf(answer));
        Assert.Equal(before, await RowsAsync(buyer, ordinary));
    }

    [Fact]
    public async Task A_new_order_for_the_buyer_is_saved_only_in_its_own_shop()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        var other = await company.CreateWarehouseAsync("OTHER");
        var buyer = await OfferAsync(company, shop);
        var ordinary = await company.CreateCustomerAsync();
        var product = await company.CreateProductAsync();

        foreach (var warehouse in new Guid?[] { other, null })
        {
            await RefusedElsewhereAsync(company.PostJsonAsync("/api/sales/orders", OrderBody(company, buyer, warehouse, product)));
        }

        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM sales.orders WHERE tenant_id = '{company.Tenant.Value}'"));
        await company.AdvanceOrderAsync(buyer, shop, product);
        await company.AdvanceOrderAsync(ordinary, other, product);
    }

    [Fact]
    public async Task A_change_cannot_leave_the_buyer_on_an_order_of_another_shop()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        var other = await company.CreateWarehouseAsync("OTHER");
        var buyer = await OfferAsync(company, shop);
        var ordinary = await company.CreateCustomerAsync();
        var product = await company.CreateProductAsync();
        var own = await company.AdvanceOrderAsync(buyer, shop, product);
        var theirs = await company.AdvanceOrderAsync(ordinary, other, product);

        // The buyer moved to another shop, and another shop's order given to the buyer.
        await RefusedElsewhereAsync(company.PutJsonAsync($"/api/sales/orders/{own}", OrderBody(company, buyer, other, product, version: 1)));
        await RefusedElsewhereAsync(company.PutJsonAsync($"/api/sales/orders/{theirs}", OrderBody(company, buyer, other, product, version: 1)));

        Assert.Equal(2, await CountAsync(
            $"SELECT count(*) FROM sales.orders WHERE tenant_id = '{company.Tenant.Value}' AND version = 1"));
        var moved = await company.PutJsonAsync($"/api/sales/orders/{theirs}", OrderBody(company, buyer, shop, product, version: 1));
        Assert.True(moved.StatusCode == HttpStatusCode.OK, await moved.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Money_is_not_taken_on_an_order_with_another_shops_buyer()
    {
        await using var company = await CompanyAsync("AZ", "AZN", "1234567890");
        await company.StopVatAsync("2026-01-01");
        var shop = await company.CreateWarehouseAsync("SHOP");
        var other = await company.CreateWarehouseAsync("OTHER");
        var buyer = await OfferAsync(company, shop);
        var product = await company.CreateProductAsync(vatRate: "18");
        await company.TakenAsync(await company.AdvanceOrderAsync(buyer, shop, product), "5.00");

        // No route saves such an order, so it is made by hand.
        var order = await company.AdvanceOrderAsync(buyer, shop, product);
        await ExecuteAsync($"UPDATE sales.orders SET warehouse_id = '{other}' WHERE id = '{order}'");

        await RefusedElsewhereAsync(company.TakeAsync(order, "5.00"));

        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM payments.order_advances WHERE order_id = '{order}'"));
    }

    private static object OrderBody(SalesHarness company, Guid customer, Guid? warehouse, Guid product, int? version = null) => new
    {
        customerId = customer,
        orderDate = company.Today,
        warehouseId = warehouse,
        version,
        lines = new[] { new { productId = product, quantity = "1", unitPrice = "20.00", discountPercent = "0" } },
    };

    private static async Task RefusedElsewhereAsync(Task<HttpResponseMessage> request)
    {
        var answer = await request;
        Assert.True(answer.StatusCode == HttpStatusCode.Conflict, $"{(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync(Ct)}");
        Assert.Equal("sales.order_advance_other_shop", await SalesHarness.CodeOf(answer));
    }

    [Fact]
    public async Task A_file_import_and_a_plain_create_neither_change_the_buyer_nor_make_another()
    {
        await using var company = await CompanyAsync("AZ", "AZN", "1234567890");
        var buyer = await OfferAsync(company, await company.CreateWarehouseAsync("SHOP"));
        var before = await RowsAsync(buyer);

        // The import adds what is missing and skips what is there: it has no way to change a record.
        var applied = await ImportTestHost.ImportAsync(
            company.Client, "customer", "Ad,Telefon\n\"Pərakəndə alıcı, Warehouse SHOP\",\nVeli,050 111 22 33\n", apply: true);
        var created = await company.PostJsonAsync(
            "/api/metadata/records/customer",
            new { data = new Dictionary<string, object?> { ["name"] = "Ann", ["country"] = "AZ", ["retailWarehouseId"] = Guid.NewGuid() } });

        Assert.Equal(200, applied.Status);
        Assert.Equal(["skipped", "created"], applied.Outcomes);
        Assert.Equal(before, await RowsAsync(buyer));
        Assert.True(created.StatusCode is HttpStatusCode.Created or HttpStatusCode.BadRequest);
        Assert.Equal(1, await CountAsync(
            $"SELECT count(*) FROM parties.parties WHERE tenant_id = '{company.Tenant.Value}' AND retail_warehouse_id IS NOT NULL"));
    }

    [Theory]
    [InlineData("SHOP")]
    [InlineData("")]
    public async Task A_warehouse_made_as_a_shop_gets_its_buyer_by_itself(string code)
    {
        await using var company = await CompanyAsync();
        var shop = Guid.Empty;

        await company.TrackedAsync(async () =>
        {
            var response = await company.PostJsonAsync(
                "/api/inventory/warehouses", new { code, name = "Corner", isActive = true, kind = "shop" });
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
            shop = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        });

        var buyer = Read(Assert.Single(await ListAsync(company)));
        Assert.Equal(("Klient detaliczny, Corner", shop, true), (buyer.Name, buyer.Warehouse, buyer.Offered));
    }

    [Fact]
    public async Task A_change_to_the_shop_kind_makes_the_buyer_and_never_brings_a_switched_off_one_back()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        Assert.Empty(await ListAsync(company));

        await company.TrackedAsync(() => KindAsync(company, shop, "shop"));
        var made = Read(Assert.Single(await ListAsync(company)));
        Assert.Equal((shop, true), (made.Warehouse, made.Offered));

        Assert.Equal(HttpStatusCode.OK, (await company.PutJsonAsync($"{Route}/{shop}", new { offered = false })).StatusCode);
        await company.TrackedAsync(async () =>
        {
            await KindAsync(company, shop, "warehouse");
            await KindAsync(company, shop, "shop");
        });

        var after = Read(Assert.Single(await ListAsync(company)));
        Assert.Equal((made.Id, false), (after.Id, after.Offered));
    }

    [Fact]
    public async Task A_shop_made_switched_off_gets_its_buyer_when_it_is_switched_on()
    {
        await using var company = await CompanyAsync();
        var shop = Guid.Empty;
        await company.TrackedAsync(async () =>
        {
            var response = await company.PostJsonAsync(
                "/api/inventory/warehouses", new { code = "SHOP", name = "Warehouse SHOP", isActive = false, kind = "shop" });
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
            shop = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        });
        Assert.Empty(await ListAsync(company));

        await company.TrackedAsync(() => KindAsync(company, shop, "shop"));

        var buyer = Read(Assert.Single(await ListAsync(company)));
        Assert.Equal((shop, true), (buyer.Warehouse, buyer.Offered));
    }

    [Fact]
    public async Task The_automatic_buyer_never_switches_on_one_that_was_switched_off_meanwhile()
    {
        await using var company = await CompanyAsync();
        var other = await company.CreateWarehouseAsync("OTHER");
        var shop = await company.CreateWarehouseAsync("SHOP");
        var buyer = await OfferAsync(company, other);
        Assert.Equal(HttpStatusCode.OK, (await company.PutJsonAsync($"{Route}/{other}", new { offered = false })).StatusCode);

        // The shop's switched-off buyer is there but not committed yet: the handler sees none, and its own insert waits on this one.
        await using var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await using (var move = new NpgsqlCommand(
            $"UPDATE parties.parties SET retail_warehouse_id = '{shop}' WHERE id = '{buyer}'", holder, transaction))
        {
            Assert.Equal(1, await move.ExecuteNonQueryAsync(Ct));
        }

        await company.TrackedAsync(async () =>
        {
            await KindAsync(company, shop, "shop");
            await Eventually.UntilAsync(
                _ => CountAsync(
                    $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {holder.ProcessID} = ANY(pg_blocking_pids(pid))"),
                waiting => waiting > 0,
                "the handler's insert waiting on the other buyer",
                Ct);
            await transaction.CommitAsync(Ct);
        });

        var after = Read(Assert.Single(await ListAsync(company)));
        Assert.Equal((buyer, shop, false), (after.Id, after.Warehouse, after.Offered));
    }

    private static async Task KindAsync(SalesHarness company, Guid warehouse, string kind)
    {
        var response = await company.PutJsonAsync(
            $"/api/inventory/warehouses/{warehouse}", new { code = "SHOP", name = "Warehouse SHOP", isActive = true, kind });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task The_buyer_follows_its_warehouses_name()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        var buyer = await OfferAsync(company, shop);

        await company.TrackedAsync(() => RenameAsync(company, shop, "Corner"));
        Assert.Equal("Klient detaliczny, Corner", Read(Assert.Single(await ListAsync(company))).Name);

        // The rename and the deactivation in one save: the deactivation has a transaction of its own.
        await company.TrackedAsync(() => RenameAsync(company, shop, "Closed corner", isActive: false));
        Assert.Equal((buyer, "Klient detaliczny, Closed corner", shop, true), Read(Assert.Single(await ListAsync(company))));
    }

    [Fact]
    public async Task An_older_rename_delivered_again_keeps_the_newest_name_and_changes_nothing()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        var buyer = await OfferAsync(company, shop);
        var tracked = await company.TrackedAsync(() => RenameAsync(company, shop, "First"));
        var older = Assert.Single(tracked.Received.MessagesOf<WarehouseRenamed>());
        await company.TrackedAsync(() => RenameAsync(company, shop, "Second"));
        var before = await RowsAsync(buyer);

        await using (var scope = company.Handler.Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(older, Ct);
        }

        Assert.Equal("Klient detaliczny, Second", Read(Assert.Single(await ListAsync(company))).Name);
        Assert.Equal(before, await RowsAsync(buyer));
    }

    [Fact]
    public async Task A_buyer_saved_by_another_between_the_read_and_the_save_is_read_again()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        var buyer = await OfferAsync(company, shop);
        var version = (await RecordAsync(company, buyer)).GetProperty("version").GetInt32();

        // Another save of the record that is not committed yet: the handler reads the old version and its own save waits on this one.
        await using var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await using (var other = new NpgsqlCommand(
            $"UPDATE parties.parties SET version = version + 1, phone = '050' WHERE id = '{buyer}'", holder, transaction))
        {
            Assert.Equal(1, await other.ExecuteNonQueryAsync(Ct));
        }

        // The tracked session fails when the handler gives up.
        await company.TrackedAsync(async () =>
        {
            await RenameAsync(company, shop, "Corner");
            await Eventually.UntilAsync(
                _ => CountAsync(
                    $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {holder.ProcessID} = ANY(pg_blocking_pids(pid))"),
                waiting => waiting > 0,
                "the handler's save waiting on the other save",
                Ct);
            await transaction.CommitAsync(Ct);
        });

        var record = await RecordAsync(company, buyer);
        Assert.Equal("Klient detaliczny, Corner", record.GetProperty("data").GetProperty("name").GetString());
        Assert.Equal("050", record.GetProperty("data").GetProperty("phone").GetString());
        Assert.Equal(version + 2, record.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task A_shop_renamed_while_its_buyer_is_being_made_still_names_it()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");

        Assert.Equal("Klient detaliczny, Corner", await NameAfterARenameDuringTheSaveAsync(company, shop, "Corner"));
    }

    [Fact]
    public async Task A_shop_renamed_while_its_buyers_name_is_being_saved_is_read_once_more()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        await OfferAsync(company, shop);
        await ExecuteAsync($"UPDATE inventory.warehouses SET name = 'First' WHERE id = '{shop}'");

        Assert.Equal("Klient detaliczny, Second", await NameAfterARenameDuringTheSaveAsync(company, shop, "Second"));
    }

    [Fact]
    public async Task Two_switches_of_one_buyer_at_once_both_succeed()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        await OfferAsync(company, shop);

        var answers = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString,
            "parties.parties",
            Ct,
            () => company.PutJsonAsync($"{Route}/{shop}", new { offered = false }),
            () => company.PutJsonAsync($"{Route}/{shop}", new { offered = false }));

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
        Assert.False(Read(Assert.Single(await ListAsync(company))).Offered);
    }

    // The offer's save waits on a lock while the shop is renamed by SQL, so no rename message exists and only the offer itself can
    // find the new name. The answer is the name it ends with.
    private async Task<string> NameAfterARenameDuringTheSaveAsync(SalesHarness company, Guid shop, string newName)
    {
        await using var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await using (var hold = new NpgsqlCommand("LOCK TABLE parties.parties IN SHARE ROW EXCLUSIVE MODE", holder, transaction))
        {
            await hold.ExecuteNonQueryAsync(Ct);
        }

        var offer = company.PutJsonAsync($"{Route}/{shop}", new { offered = true });
        await Eventually.UntilAsync(
            _ => CountAsync(
                $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {holder.ProcessID} = ANY(pg_blocking_pids(pid))"),
            waiting => waiting > 0,
            "the offer's save waiting on the lock",
            Ct);
        await ExecuteAsync($"UPDATE inventory.warehouses SET name = '{newName}' WHERE id = '{shop}'");
        await transaction.CommitAsync(Ct);

        var answer = await offer;
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return Read(await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).Name;
    }

    [Fact]
    public async Task A_posted_invoice_keeps_the_name_it_was_posted_with()
    {
        await using var company = await CompanyAsync();
        var shop = await company.CreateWarehouseAsync("SHOP");
        var product = await company.CreateProductAsync();
        await company.TrackedAsync(() => company.ReceiveAsync(shop, product, 5m, 1.00m));
        var buyer = await OfferAsync(company, shop);
        var invoice = await company.DraftAsync(buyer, shop, product, 1m, 10.00m);
        await company.TrackedAsync(async () =>
        {
            // Net 10.00 and 23 % VAT: such an invoice is posted only with its whole payment.
            var posted = await company.PostJsonAsync(
                $"/api/sales/invoices/{invoice}/post", new { payment = new { method = "cash", amount = "12.30" } });
            Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        });

        await company.TrackedAsync(() => RenameAsync(company, shop, "Corner"));

        var read = await company.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        Assert.Equal("Klient detaliczny, Warehouse SHOP", read.GetProperty("buyerName").GetString());
        Assert.Equal("Klient detaliczny, Corner", Read(Assert.Single(await ListAsync(company))).Name);
    }

    private async Task<SalesHarness> CompanyAsync(string country = "PL", string currency = "PLN", string taxId = "1111111111")
    {
        var company = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "retail", country, currency, taxId);
        await company.InitializeAsync();
        return company;
    }

    private static async Task<Guid> OfferAsync(SalesHarness company, Guid warehouse)
    {
        var response = await company.PutJsonAsync($"{Route}/{warehouse}", new { offered = true });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<IReadOnlyList<JsonElement>> ListAsync(SalesHarness company) =>
        [.. (await company.Client.GetFromJsonAsync<JsonElement>(Route, Ct)).EnumerateArray()];

    private static (Guid Id, string Name, Guid Warehouse, bool Offered) Read(JsonElement buyer) => (
        buyer.GetProperty("id").GetGuid(),
        buyer.GetProperty("name").GetString()!,
        buyer.GetProperty("warehouseId").GetGuid(),
        buyer.GetProperty("offered").GetBoolean());

    private static Task<JsonElement> RecordAsync(SalesHarness company, Guid id) =>
        company.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/customer/{id}", Ct);

    private static async Task RenameAsync(SalesHarness company, Guid warehouse, string name, bool isActive = true)
    {
        var response = await company.PutJsonAsync($"/api/inventory/warehouses/{warehouse}", new { code = "SHOP", name, isActive });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<HttpResponseMessage> DeleteAsync(SalesHarness company, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, path);
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(company.Client));
        return await company.Client.SendAsync(request, Ct);
    }

    /// <summary>What a write could change of the given parties, their addresses and their contacts.</summary>
    private async Task<IReadOnlyList<string>> RowsAsync(params Guid[] parties)
    {
        var ids = string.Join(", ", parties.Select(id => $"'{id}'"));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT concat_ws('|', id, name, kind, is_customer, is_supplier, is_active, phone, group_id, version) FROM parties.parties WHERE id IN ({ids})
             UNION ALL SELECT concat_ws('|', id, line1, postal_code) FROM parties.party_addresses WHERE party_id IN ({ids})
             UNION ALL SELECT concat_ws('|', id, name) FROM parties.party_contacts WHERE party_id IN ({ids})
             ORDER BY 1
             """,
            Ct);
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(sql, owner);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }
}
