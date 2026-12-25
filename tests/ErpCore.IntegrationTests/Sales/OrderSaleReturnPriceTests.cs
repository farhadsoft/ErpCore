using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A sale of an order marked for deletion and brought back: a member with a price limit does not get the room of another order line at
/// its own lower price. What the order still holds at a line's own price and discount passes; the rest is asked at today's prices. A
/// member without a limit brings a sale back as before.
/// </summary>
public sealed class OrderSaleReturnPriceTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "unmark-price");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 100m, 10.00m));
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    /// <summary>The seller's lowest price is 90, and the returning 5 at 80 net can only fit the line at 100.</summary>
    [Theory]
    [InlineData("80.00", "0")]
    [InlineData("100.00", "20")]
    public async Task A_marked_sale_brought_back_by_a_limited_seller_does_not_take_another_lines_room_at_its_low_price(
        string price,
        string discount)
    {
        var (order, cheap, _) = await TwoPriceOrderAsync(price, discount);
        var seller = await LimitedSellerAsync("10");

        var first = await SoldByAsync(seller, order, cheap);
        await OkAsync(seller, $"/api/sales/invoices/{first}/mark-for-deletion");
        await SoldByAsync(seller, order, cheap);

        // The cheap line is taken by the second sale; only the line at 100 has room, and 80 is below the seller's 90.
        await RefusedAsync(
            await BffHarness.PostJsonAsync(seller, $"/api/sales/invoices/{first}/unmark-for-deletion", new { }),
            HttpStatusCode.Conflict,
            "sales.price_below_minimum");
    }

    /// <summary>The money: whatever the unmark answers, the seller never posts more at 80 than the order holds at 80.</summary>
    [Fact]
    public async Task A_limited_seller_never_posts_more_at_the_low_price_than_the_order_holds_at_it()
    {
        var (order, cheap, _) = await TwoPriceOrderAsync();
        var seller = await LimitedSellerAsync("10");

        var first = await SoldByAsync(seller, order, cheap);
        await OkAsync(seller, $"/api/sales/invoices/{first}/mark-for-deletion");
        var second = await SoldByAsync(seller, order, cheap);
        await BffHarness.PostJsonAsync(seller, $"/api/sales/invoices/{first}/unmark-for-deletion", new { });

        // The second sale is the order's own 5 at 80 and always posts; the first one is the sale that came back.
        var own = await BffHarness.PostJsonAsync(seller, $"/api/sales/invoices/{second}/post", new { });
        Assert.True(own.StatusCode == HttpStatusCode.OK, await own.Content.ReadAsStringAsync(Ct));
        await BffHarness.PostJsonAsync(seller, $"/api/sales/invoices/{first}/post", new { });

        var postedLow = 0m;
        foreach (var invoice in new[] { first, second })
        {
            var read = await ReadAsync($"/api/sales/invoices/{invoice}");
            if (read.GetProperty("status").GetString() == "posted")
            {
                postedLow += read.GetProperty("lines").EnumerateArray()
                    .Where(line => SalesHarness.Amount(line.GetProperty("unitPrice")) < 90m)
                    .Sum(line => SalesHarness.Amount(line.GetProperty("quantity")));
            }
        }

        var status = (await ReadAsync($"/api/sales/orders/{order}")).GetProperty("status").GetString();
        Assert.True(
            postedLow <= 5m,
            $"{postedLow} pieces were posted at 80.00 by a seller whose lowest price is 90.00; "
            + $"the order holds 5 at 80.00 and 5 at 100.00. Order status: {status}.");
    }

    /// <summary>An override holder brings the sale back as before, and what passes only by the override is recorded.</summary>
    [Fact]
    public async Task A_member_without_a_price_limit_brings_the_marked_sale_back_as_before()
    {
        var (order, cheap, _) = await TwoPriceOrderAsync();

        var first = await SoldByAsync(_sales.Client, order, cheap);
        await OkAsync(_sales.Client, $"/api/sales/invoices/{first}/mark-for-deletion");
        await SoldByAsync(_sales.Client, order, cheap);
        await OkAsync(_sales.Client, $"/api/sales/invoices/{first}/unmark-for-deletion");

        var entry = Assert.Single(await PriceEntriesAsync(first));
        Assert.StartsWith("below_floor ", entry, StringComparison.Ordinal);
        Assert.Contains("line 1", entry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_limited_seller_brings_back_a_sale_the_order_still_has_room_for_at_its_price()
    {
        var (order, cheap, _) = await TwoPriceOrderAsync();
        var seller = await LimitedSellerAsync("10");

        var sale = await SoldByAsync(seller, order, cheap);
        await OkAsync(seller, $"/api/sales/invoices/{sale}/mark-for-deletion");
        await OkAsync(seller, $"/api/sales/invoices/{sale}/unmark-for-deletion");

        await OkAsync(seller, $"/api/sales/invoices/{sale}/post");
    }

    /// <summary>The order has no room left at 100 and some at 80; 100 is above the seller's 90, so the sale comes back.</summary>
    [Fact]
    public async Task A_sale_beyond_the_room_at_its_price_comes_back_when_the_price_passes_today()
    {
        var (order, _, dear) = await TwoPriceOrderAsync();
        var seller = await LimitedSellerAsync("10");

        var first = await SoldByAsync(seller, order, dear);
        await OkAsync(seller, $"/api/sales/invoices/{first}/mark-for-deletion");
        await SoldByAsync(seller, order, dear);

        await OkAsync(seller, $"/api/sales/invoices/{first}/unmark-for-deletion");
    }

    /// <summary>Six at 80 while the order holds five at 80: the piece beyond is asked at today's price.</summary>
    [Fact]
    public async Task A_sale_holding_more_at_the_low_price_than_the_order_does_not_come_back()
    {
        var (order, cheap, _) = await TwoPriceOrderAsync();
        var seller = await LimitedSellerAsync("10");
        var sale = await SoldByAsync(_sales.Client, order, cheap);
        await ChangeQuantityAsync(sale, "6", "80.00");
        await OkAsync(seller, $"/api/sales/invoices/{sale}/mark-for-deletion");

        await RefusedAsync(
            await BffHarness.PostJsonAsync(seller, $"/api/sales/invoices/{sale}/unmark-for-deletion", new { }),
            HttpStatusCode.Conflict,
            "sales.price_below_minimum");
    }

    /// <summary>Two order lines at 80 share their room: one invoice line of eight fits the ten they hold.</summary>
    [Fact]
    public async Task Order_lines_of_one_price_share_their_room()
    {
        var (order, first, _) = await OrderOfTwoAsync(("80.00", "0"), ("80.00", "0"));
        var seller = await LimitedSellerAsync("10");
        var sale = await SoldByAsync(_sales.Client, order, first);
        await ChangeQuantityAsync(sale, "8", "80.00");
        await OkAsync(seller, $"/api/sales/invoices/{sale}/mark-for-deletion");

        await OkAsync(seller, $"/api/sales/invoices/{sale}/unmark-for-deletion");
    }

    [Fact]
    public async Task Room_at_a_price_on_one_product_does_not_cover_another()
    {
        var other = await _sales.CreateProductAsync("P-2");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, other, 100m, 10.00m));
        await ListPriceAsync(100m);
        var written = await _sales.PostJsonAsync("/api/sales/orders", new
        {
            customerId = _customer,
            orderDate = _sales.Today,
            warehouseId = _warehouse,
            lines = new[]
            {
                new { productId = _product, quantity = "5", unitPrice = "80.00", discountPercent = "0" },
                new { productId = _product, quantity = "5", unitPrice = "100.00", discountPercent = "0" },
                new { productId = other, quantity = "5", unitPrice = "80.00", discountPercent = "0" },
            },
        });
        Assert.True(written.StatusCode == HttpStatusCode.Created, await written.Content.ReadAsStringAsync(Ct));
        var created = await written.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var (order, cheap) = (created.GetProperty("id").GetGuid(), created.GetProperty("lines")[0].GetProperty("id").GetGuid());
        var seller = await LimitedSellerAsync("10");

        var first = await SoldByAsync(seller, order, cheap);
        await OkAsync(seller, $"/api/sales/invoices/{first}/mark-for-deletion");
        await SoldByAsync(seller, order, cheap);

        await RefusedAsync(
            await BffHarness.PostJsonAsync(seller, $"/api/sales/invoices/{first}/unmark-for-deletion", new { }),
            HttpStatusCode.Conflict,
            "sales.price_below_minimum");
    }

    /// <summary>The order is edited while its only sale is marked, then the old sale comes back.</summary>
    [Fact]
    public async Task A_marked_sale_does_not_come_back_at_a_price_the_order_no_longer_has()
    {
        await ListPriceAsync(100m);
        var written = await _sales.PostJsonAsync("/api/sales/orders", OrderBody("80.00", version: null));
        Assert.True(written.StatusCode == HttpStatusCode.Created, await written.Content.ReadAsStringAsync(Ct));
        var created = await written.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var (order, line) = (created.GetProperty("id").GetGuid(), created.GetProperty("lines")[0].GetProperty("id").GetGuid());
        var seller = await LimitedSellerAsync("10");

        var sale = await SoldByAsync(seller, order, line);
        await OkAsync(seller, $"/api/sales/invoices/{sale}/mark-for-deletion");

        // The administrator withdraws the special price: the order now holds 5 at 100.
        var version = (await ReadAsync($"/api/sales/orders/{order}")).GetProperty("version").GetInt32();
        var changed = await _sales.PutJsonAsync($"/api/sales/orders/{order}", OrderBody("100.00", version));
        Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(Ct));

        await RefusedAsync(
            await BffHarness.PostJsonAsync(seller, $"/api/sales/invoices/{sale}/unmark-for-deletion", new { }),
            HttpStatusCode.Conflict,
            "sales.price_below_minimum");
    }

    private object OrderBody(string unitPrice, int? version) => new
    {
        customerId = _customer,
        orderDate = _sales.Today,
        warehouseId = _warehouse,
        version,
        lines = new[] { new { productId = _product, quantity = "5", unitPrice, discountPercent = "0" } },
    };

    /// <summary>Written today by the administrator: 5 at 80 net (a special price) and 5 at the list's 100. The seller's lowest is 90.</summary>
    private Task<(Guid Order, Guid Cheap, Guid Dear)> TwoPriceOrderAsync(string price = "80.00", string discount = "0") =>
        OrderOfTwoAsync((price, discount), ("100.00", "0"));

    private async Task<(Guid Order, Guid First, Guid Second)> OrderOfTwoAsync(
        (string Price, string Discount) first,
        (string Price, string Discount) second)
    {
        await ListPriceAsync(100m);
        var written = await _sales.PostJsonAsync("/api/sales/orders", new
        {
            customerId = _customer,
            orderDate = _sales.Today,
            warehouseId = _warehouse,
            lines = new[]
            {
                new { productId = _product, quantity = "5", unitPrice = first.Price, discountPercent = first.Discount },
                new { productId = _product, quantity = "5", unitPrice = second.Price, discountPercent = second.Discount },
            },
        });
        Assert.True(written.StatusCode == HttpStatusCode.Created, await written.Content.ReadAsStringAsync(Ct));
        var order = await written.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var lines = order.GetProperty("lines");
        return (order.GetProperty("id").GetGuid(), lines[0].GetProperty("id").GetGuid(), lines[1].GetProperty("id").GetGuid());
    }

    private async Task ListPriceAsync(decimal price)
    {
        var standard = (await ReadAsync("/api/catalog/price-lists")).EnumerateArray()
            .Single(list => list.GetProperty("isDefault").GetBoolean()).GetProperty("id").GetGuid();
        var priced = await _sales.PutJsonAsync(
            $"/api/catalog/price-lists/{standard}/items",
            new { productId = _product, unitPrice = SalesHarness.Text(price), validFrom = _sales.Today });
        Assert.True(priced.IsSuccessStatusCode, await priced.Content.ReadAsStringAsync(Ct));
    }

    private async Task<HttpClient> LimitedSellerAsync(string maxDiscountPercent)
    {
        var seller = await MemberAsync(_sales.Handler, _sales.Client, "Sales");
        var membership = await MembershipAsync(_sales.Client, seller.Email);
        var limited = await _sales.PutJsonAsync($"/api/identity/members/{membership}/selling-limit", new { maxDiscountPercent });
        Assert.Equal(HttpStatusCode.NoContent, limited.StatusCode);
        return seller.Browser;
    }

    /// <summary>Sells the whole of one order line at the order's own price: five pieces.</summary>
    private async Task<Guid> SoldByAsync(HttpClient who, Guid order, Guid line)
    {
        var response = await BffHarness.PostJsonAsync(
            who,
            $"/api/sales/orders/{order}/invoice",
            new { issueDate = _sales.Today, warehouseId = _warehouse, lines = new[] { new { orderLineId = line, quantity = "5" } } });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>The administrator changes the quantity of the draft's one line, its price kept.</summary>
    private async Task ChangeQuantityAsync(Guid invoice, string quantity, string unitPrice)
    {
        var read = await ReadAsync($"/api/sales/invoices/{invoice}");
        var saved = await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", new
        {
            customerId = _customer,
            issueDate = read.GetProperty("issueDate").GetString(),
            warehouseId = _warehouse,
            version = read.GetProperty("version").GetInt32(),
            lines = new[] { new { productId = _product, quantity, unitPrice, discountPercent = "0" } },
        });
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
    }

    private async Task<List<string>> PriceEntriesAsync(Guid document)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT action || ' ' || changes::text FROM audit.entries WHERE entity_type = 'sales.price_limit' AND entity_id = '{document}' AND tenant_id = '{_sales.Tenant.Value}' ORDER BY occurred_at, id",
            Ct);
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task OkAsync(HttpClient who, string path)
    {
        var response = await BffHarness.PostJsonAsync(who, path, new { });
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} answered {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
    }

    private static async Task RefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"expected {(int) status} {code}, got {(int) response.StatusCode}: {body}");
        Assert.Equal(code, await SalesHarness.CodeOf(response));
    }
}
