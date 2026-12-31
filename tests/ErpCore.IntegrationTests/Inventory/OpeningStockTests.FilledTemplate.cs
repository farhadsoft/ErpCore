using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>The opening stock template with the company's goods in it (ERPCO-959): only the quantity is left to type.</summary>
public sealed partial class OpeningStockTests
{
    [Fact]
    public async Task The_filled_template_has_every_active_good_and_loads_once_its_quantities_are_typed()
    {
        await _company.CreateWarehouseAsync();
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var priced = await ProductAsync(_company, "0070");
        await ProductAsync(_company, "007");
        await _company.CreateProductAsync("WORK", "service", "18");
        await ChangeAsync(await ProductAsync(_company, "OLD"), "is_active = false");
        await ChangeAsync(await ProductAsync(_company, "MARKED"), "deletion_marked = true");
        await using var other = await OpenCompanyAsync("AZ", "AZN");
        await ProductAsync(other, "THEIRS");
        await CostAsync(priced, "4.1");

        Assert.Equal("""{"goods":2,"rowsPerFile":2000,"files":1}""", (await ReadAsync(_company, $"{Route}/import/goods")).GetRawText());
        var response = await TemplateAsync(shop, "az");
        Assert.Equal("opening-stock.xlsx", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName);
        using var workbook = await WorkbookAsync(response);
        var sheet = workbook.Worksheet(1);

        Assert.Equal(
            [
                "Anbar|Kod|Ad|Vahid|Miqdar|Maya dəyəri (ƏDV-siz)",
                "SHOP|007|Widget|Ədəd||",
                "SHOP|0070|Widget|Ədəd||4,10",
            ],
            Lines(sheet, 6));
        Assert.All(sheet.Range(2, 1, 3, 6).Cells(), cell => Assert.Equal("@", cell.Style.NumberFormat.Format));

        // Untouched, the file is a file of rows without stock.
        Assert.Equal(["empty", "empty"], Texts(await LoadedAsync(await SendFileAsync("import", Saved(workbook), XlsxType)), "rows", "outcome"));

        sheet.Cell(3, 5).Value = "2,5";
        var loaded = await LoadedAsync(await SendFileAsync("import/apply", Saved(workbook), XlsxType));
        Assert.Equal("SHOP|1|10.25", Summary(Assert.Single(loaded.GetProperty("documents").EnumerateArray())));
    }

    [Fact]
    public async Task The_filled_template_has_a_cost_only_for_a_caller_with_the_cost_right()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        await CostAsync(await ProductAsync(_company, "P-1"), "1234.5678");

        using var opener = await MemberAsync("inventory.opening");
        using var both = await MemberAsync("inventory.opening", "inventory.cost.read");
        using var hidden = await WorkbookAsync(await TemplateAsync(warehouse, "en", browser: opener));
        using var shown = await WorkbookAsync(await TemplateAsync(warehouse, "en", browser: both));

        Assert.Equal("MAIN|P-1|Widget|Piece||", Lines(hidden.Worksheet(1), 6)[1]);
        Assert.DoesNotContain(hidden.Worksheets.SelectMany(sheet => sheet.CellsUsed()), cell => cell.GetString().Contains("1234", StringComparison.Ordinal));
        Assert.Equal("MAIN|P-1|Widget|Piece||1234.5678", Lines(shown.Worksheet(1), 6)[1]);
    }

    [Fact]
    public async Task The_filled_template_leaves_out_a_cost_that_starts_later_or_is_in_another_currency()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        await CostAsync(await ProductAsync(_company, "P-1"), "5");
        await CostAsync(await ProductAsync(_company, "P-2"), "6", _today.AddDays(1));

        using var today = await WorkbookAsync(await TemplateAsync(warehouse, "en"));
        Assert.Equal(["MAIN|P-1|Widget|Piece||5.00", "MAIN|P-2|Widget|Piece||"], Lines(today.Worksheet(1), 6)[1..]);

        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE catalog.price_lists SET currency = 'EUR' WHERE tenant_id = '{_company.Tenant.Value}' AND standard_kind = 'cost'",
                Ct);
        }

        using var foreign = await WorkbookAsync(await TemplateAsync(warehouse, "en"));
        Assert.Equal("MAIN|P-1|Widget|Piece||", Lines(foreign.Worksheet(1), 6)[1]);
    }

    [Fact]
    public async Task The_filled_template_has_an_empty_series_for_a_company_that_keeps_series()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        await KeepValuesAsync(await ProductAsync(_company, "P-1"));

        using var workbook = await WorkbookAsync(await TemplateAsync(warehouse, "az"));

        Assert.Equal(
            ["Anbar|Kod|Ad|Vahid|Seriya|Miqdar|Maya dəyəri (ƏDV-siz)", "MAIN|P-1|Widget|Ədəd|||"],
            Lines(workbook.Worksheet(1), 7));
    }

    [Fact]
    public async Task More_goods_than_a_file_holds_are_split_and_none_is_lost()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $$"""
                INSERT INTO catalog.products (id, tenant_id, code, name, kind, unit_code, vat_rate_code, is_active, custom, version, created_at, updated_at)
                SELECT gen_random_uuid(), '{{_company.Tenant.Value}}', 'N-' || lpad(n::text, 5, '0'), '=SUM(1)', 'goods', 'C62', '18', true, '{}', 1, now(), now()
                  FROM generate_series(1, 2001) n
                """,
                Ct);
        }

        Assert.Equal("""{"goods":2001,"rowsPerFile":2000,"files":2}""", (await ReadAsync(_company, $"{Route}/import/goods")).GetRawText());
        var first = await TemplateAsync(warehouse, "en");
        Assert.Contains("opening-stock-1.xlsx", first.Content.Headers.ContentDisposition?.ToString(), StringComparison.Ordinal);
        using var one = await WorkbookAsync(first);
        using var two = await WorkbookAsync(await TemplateAsync(warehouse, "en", part: 2));
        Assert.Equal(
            Enumerable.Range(1, 2001).Select(n => $"N-{n:D5}"),
            Lines(one.Worksheet(1), 2)[1..].Concat(Lines(two.Worksheet(1), 2)[1..]).Select(line => line.Split('|')[1]));

        // A name that a spreadsheet would run is text.
        Assert.Equal("MAIN|N-00001|'=SUM(1)", Lines(one.Worksheet(1), 3)[1]);

        foreach (var part in (int[])[0, 3, int.MaxValue])
        {
            var refused = await TemplateAsync(warehouse, "en", part: part);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct)).RootElement;
            Assert.Equal("inventory.opening_template_part", problem.GetProperty("code").GetString());
            Assert.Equal(2, problem.GetProperty("files").GetInt32());
        }
    }

    [Fact]
    public async Task The_filled_template_is_for_an_active_warehouse_of_the_company_and_may_have_no_goods()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        await using var other = await OpenCompanyAsync("AZ", "AZN");
        using (var empty = await WorkbookAsync(await TemplateAsync(warehouse, "en")))
        {
            Assert.Equal(["Warehouse|Code|Name|Unit|Quantity|Unit cost (excl. VAT)"], Lines(empty.Worksheet(1), 6));
        }

        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.warehouses SET is_active = false WHERE id = '{warehouse}'", Ct);
        }

        foreach (var unknown in (Guid[])[warehouse, await other.CreateWarehouseAsync(), Guid.NewGuid()])
        {
            var refused = await TemplateAsync(unknown, "en");
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.Equal("inventory.warehouse_not_found", await SalesHarness.CodeOf(refused));
        }
    }

    private Task<HttpResponseMessage> TemplateAsync(Guid warehouse, string language, int? part = null, HttpClient? browser = null) =>
        (browser ?? _company.Client).GetAsync(
            $"{Route}/import/template?language={language}&warehouseId={warehouse}{(part is { } number ? $"&part={number}" : "")}", Ct);

    private static async Task<XLWorkbook> WorkbookAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}");
        return new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct)));
    }

    /// <summary>Every row in use, header first, with an empty cell kept as nothing between two bars.</summary>
    private static List<string> Lines(IXLWorksheet sheet, int columns) =>
        [.. sheet.RowsUsed().Select(row => string.Join('|', Enumerable.Range(1, columns).Select(column => row.Cell(column).GetString())))];

    private async Task ChangeAsync(Guid product, string change)
    {
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(owner, $"UPDATE catalog.products SET {change} WHERE id = '{product}'", Ct);
    }

    private async Task CostAsync(Guid product, string price, DateOnly? from = null)
    {
        await using var owner = await OwnerAsync();
        var list = Assert.Single(await TestDatabase.StringsAsync(
            owner, $"SELECT id::text FROM catalog.price_lists WHERE tenant_id = '{_company.Tenant.Value}' AND standard_kind = 'cost'", Ct));
        var response = await _company.PutJsonAsync(
            $"/api/catalog/price-lists/{list}/items", new { productId = product, unitPrice = price, validFrom = Iso(from ?? _today) });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }
}
