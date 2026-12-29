using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Contracts;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>GH #1443: an opening refused for moved stock names the documents that moved it.</summary>
public sealed partial class OpeningStockTests
{
    [Fact]
    public async Task A_refusal_for_moved_stock_names_the_documents_the_caller_may_see()
    {
        // An invoice is posted here, and a document posted in AZ prints the seller's tax id.
        await _company.DisposeAsync();
        _company = await OpenCompanyAsync("AZ", "AZN", "1234567890");
        var warehouse = await _company.CreateWarehouseAsync("MAIN");
        var customer = await _company.CreateCustomerAsync();
        var product = await ProductAsync(_company, "P-1");
        await ImportChartAsync(warehouse);
        var receipt = await NumberOfAsync("/api/inventory/receipts", new { warehouseId = warehouse, lines = new[] { Line(product, "10", "1.00") } });

        var invoice = await _company.DraftAsync(customer, warehouse, product, 2m, 3m, issueDate: Iso(_today));
        var sold = await _company.PostAndReadAsync(invoice);
        var created = await _company.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new
            {
                issueDate = Iso(_today),
                lines = new[] { new { invoiceLineId = sold.GetProperty("lines")[0].GetProperty("id").GetGuid(), quantity = "1" } },
            });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var note = await _company.PostAndReadAsync((await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
        var count = await CountPostedAsync(warehouse, product, "8");

        var stock = new[] { $"count {count}", $"receipt {receipt}" };
        var sales = new[] { $"credit_note {note.GetProperty("number").GetString()}", $"invoice {sold.GetProperty("number").GetString()}" };

        var refused = await OpenAsync(_company, warehouse, _today, Line(product, "1", "10.00"));
        var (documents, all) = await MovedByAsync(refused, "inventory.opening_stock_moved");
        Assert.Equal([.. stock.Concat(sales).Order(StringComparer.Ordinal)], documents);
        Assert.Equal(4, all);

        // Without sales.read the sales documents are counted, not named; without inventory.read, neither are the stock ones.
        using var reader = await MemberAsync(InventoryPermissions.Read, InventoryPermissions.Opening);
        var body = new { warehouseId = warehouse, asOf = Iso(_today), lines = new[] { Line(product, "1", "10.00") } };
        (documents, all) = await MovedByAsync(await BffHarness.PostJsonAsync(reader, Route, body), "inventory.opening_stock_moved");
        Assert.Equal(stock, documents);
        Assert.Equal(4, all);

        using var opener = await MemberAsync(InventoryPermissions.Opening);
        (documents, all) = await MovedByAsync(await BffHarness.PostJsonAsync(opener, Route, body), "inventory.opening_stock_moved");
        Assert.Empty(documents);
        Assert.Equal(4, all);
    }

    [Fact]
    public async Task A_cancel_refusal_names_a_count_that_found_no_difference()
    {
        var warehouse = await _company.CreateWarehouseAsync("MAIN");
        var product = await ProductAsync(_company, "P-1");
        var document = await OpenedAsync(warehouse, _today, Line(product, "5", "10.00"));
        var count = await CountPostedAsync(warehouse, product, "5");

        var (documents, all) = await MovedByAsync(await CancelAsync(document), "inventory.opening_cancel_moved");

        Assert.Equal([$"count {count}"], documents);
        Assert.Equal(1, all);
    }

    [Fact]
    public async Task A_refusal_names_five_documents_of_a_product_and_counts_the_rest()
    {
        var warehouse = await _company.CreateWarehouseAsync("MAIN");
        var product = await ProductAsync(_company, "P-1");
        for (var receipt = 0; receipt < 6; receipt++)
        {
            await _company.ReceiveAsync(warehouse, product, 1m, 1.00m, _company.Today);
        }

        var (documents, all) = await MovedByAsync(
            await OpenAsync(_company, warehouse, _today, Line(product, "1", "10.00")), "inventory.opening_stock_moved");

        Assert.Equal(5, documents.Length);
        Assert.Equal(6, all);
    }

    private async Task<string> NumberOfAsync(string path, object body) =>
        (await PostedAsync(await _company.PostJsonAsync(path, body))).GetProperty("number").GetString()!;

    private async Task<string> CountPostedAsync(Guid warehouse, Guid product, string counted)
    {
        var draft = await _company.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = counted } } });
        Assert.True(draft.StatusCode == HttpStatusCode.Created, await draft.Content.ReadAsStringAsync(Ct));
        var id = (await draft.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await _company.PostJsonAsync($"/api/inventory/counts/{id}/post", new { });
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        return (await ReadAsync(_company, $"/api/inventory/counts/{id}")).GetProperty("number").GetString()!;
    }

    /// <summary>The named documents of the refusal's one product, as "kind number" in order, and how many moved it in all.</summary>
    private static async Task<(string[] Documents, int All)> MovedByAsync(HttpResponseMessage refused, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(code, body.GetProperty("code").GetString());
        var product = Assert.Single(body.GetProperty("products").EnumerateArray());
        return (Named(product), product.GetProperty("documentCount").GetInt32());
    }

    private static string[] Named(JsonElement product) =>
        [.. product.GetProperty("documents").EnumerateArray()
            .Select(document => $"{document.GetProperty("kind").GetString()} {document.GetProperty("number").GetString()}")
            .Order(StringComparer.Ordinal)];
}
