using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>A cancelled goods receipt and its reversal took each other back: opening stock sees neither (7b, plan section 9).</summary>
public sealed partial class OpeningStockTests
{
    [Fact]
    public async Task An_opening_can_be_cancelled_once_the_receipt_after_it_is_cancelled()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var opening = await OpenedAsync(warehouse, _today, Line(product, "5", "10.00"));
        var receipt = await ReceiptDocumentAsync(warehouse, product, "3", "12.00", null);

        var standing = await CancelAsync(opening);
        Assert.Equal("inventory.opening_cancel_moved", await SalesHarness.CodeOf(standing));
        await CancelledAsync(await CancelReceiptAsync(receipt));

        var cancelled = await CancelAsync(opening);

        Assert.True(cancelled.StatusCode == HttpStatusCode.OK, await cancelled.Content.ReadAsStringAsync(Ct));
        Assert.Equal(0m, await _company.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task The_price_of_a_cancelled_receipt_is_not_put_back_by_a_cancelled_opening()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var receipt = await ReceiptDocumentAsync(warehouse, product, "5", "99.00", null);
        await CancelledAsync(await CancelReceiptAsync(receipt));
        var opening = await OpenedAsync(warehouse, _today, Line(product, "1", "10.00"));

        await CancelledAsync(await CancelAsync(opening));

        await using var owner = await OwnerAsync();
        Assert.Equal(
            ["0.0000"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT round(last_unit_cost, 4)::text FROM inventory.stock_balances WHERE tenant_id = '{_company.Tenant.Value}' AND product_id = '{product}'",
                Ct));
    }

    [Fact]
    public async Task A_file_adds_the_whole_quantity_when_the_receipt_that_held_it_was_cancelled()
    {
        await _company.CreateWarehouseAsync();
        var warehouse = await WarehouseIdAsync("MAIN");
        var product = await ProductAsync(_company, "P-1");
        var receipt = await ReceiptDocumentAsync(warehouse, product, "10", "10.00", _today.AddDays(-1));
        await CancelledAsync(await CancelReceiptAsync(receipt));

        var load = await LoadedAsync(await ApplyFileAsync(Header + "MAIN,P-1,10,10.00\n"));

        Assert.Equal("total 1, new 1, existing 0, empty 0, invalid 0, rounded 0, notBooked 0", Counts(load));
        Assert.Equal(10m, await _company.StockAsync(warehouse, product));
    }

    private async Task<Guid> ReceiptDocumentAsync(Guid warehouse, Guid product, string quantity, string unitCost, DateOnly? date)
    {
        var response = await _company.PostJsonAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, documentDate = date is { } chosen ? Iso(chosen) : null, lines = new[] { new { productId = product, quantity, unitCost } } });
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("documentId").GetGuid();
    }

    private Task<HttpResponseMessage> CancelReceiptAsync(Guid receipt) =>
        _company.PostJsonAsync($"/api/inventory/receipts/{receipt}/cancel", new { reason = "Mistake" });
}
