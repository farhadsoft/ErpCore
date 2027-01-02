using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>The value column of an opening stock file (plan 58, part B): one row per value of a product in a warehouse.</summary>
public sealed partial class OpeningStockTests
{
    private const string ValueHeader = "warehouse,code,characteristic,quantity,unitCost\n";

    [Fact]
    public async Task A_file_loads_each_value_on_a_row_of_its_own_and_loading_it_again_adds_nothing()
    {
        await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await KeepValuesAsync(product);
        const string File = ValueHeader + "MAIN,P-1,Ag,5,10\nMAIN,P-1,Qara,3,10\n";

        var preview = await LoadedAsync(await CheckFileAsync(File));

        Assert.Equal(["new", "new"], Texts(preview, "rows", "outcome"));
        Assert.Equal(["Ag", "Qara"], Texts(preview, "rows", "characteristic"));
        Assert.Empty(await ValuesAsync());

        var loaded = await LoadedAsync(await ApplyFileAsync(File));

        Assert.Equal(2, Assert.Single(loaded.GetProperty("documents").EnumerateArray()).GetProperty("lineCount").GetInt32());
        Assert.Equal(["Ag", "Qara"], await ValuesAsync());
        Assert.Equal(["-|0", "Ag|5", "Qara|3"], await ValuePartsAsync(product));

        // The same values in other letters are the same values.
        var again = await LoadedAsync(await ApplyFileAsync(ValueHeader + "MAIN,P-1,AG,5,10\nMAIN,P-1,qara,3,10\n"));

        Assert.Equal(0, again.GetProperty("counts").GetProperty("new").GetInt32());
        Assert.Equal(2, again.GetProperty("counts").GetProperty("existing").GetInt32());
        Assert.Equal(["Ag", "Qara"], await ValuesAsync());
    }

    [Fact]
    public async Task A_wrong_value_refuses_the_file_and_makes_no_value()
    {
        await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await ProductAsync(_company, "P-2");
        const string Named = ValueHeader + "MAIN,P-1,Ag,5,10\n";

        // The company keeps no series yet.
        await RowsRefusedAsync(await ApplyFileAsync(Named), "2|inventory.opening_row_characteristic_off");

        await KeepValuesAsync(product);
        await RowsRefusedAsync(
            await ApplyFileAsync(Named + "MAIN,P-1,,3,10\nMAIN,P-2,Ag,1,10\n"),
            "3|inventory.opening_row_characteristic_required",
            "4|inventory.opening_row_characteristic_not_tracked");

        // A row without its value and without a cost says both, in the check and in the refused load (decision 174).
        const string NoValueNoCost = ValueHeader + "MAIN,P-1,,3,\n";
        string[] both = ["inventory.opening_row_characteristic_required", "inventory.opening_row_cost"];
        var shown = (await LoadedAsync(await CheckFileAsync(NoValueNoCost))).GetProperty("rows")[0];
        Assert.Equal(both, Texts(shown, "errors", "code"));
        using var load = await ApplyFileAsync(NoValueNoCost);
        using var refused = JsonDocument.Parse(await load.Content.ReadAsStringAsync(Ct));
        Assert.Equal(both, Texts(refused.RootElement.GetProperty("rows")[0], "errors", "code"));

        Assert.Empty(await ValuesAsync());
        await AssertNothingPostedAsync(_company);
    }

    /// <summary>Pieces of another value say nothing about the one the row leaves out, so its missing cost does not wait (decision 174).</summary>
    [Fact]
    public async Task A_row_without_its_value_says_its_missing_cost_beside_another_value_s_pieces()
    {
        await _company.CreateWarehouseAsync();
        await KeepValuesAsync(await ProductAsync(_company, "P-1"));
        await LoadedAsync(await ApplyFileAsync(ValueHeader + "MAIN,P-1,Ag,10,10\n"));

        var row = (await LoadedAsync(await CheckFileAsync(ValueHeader + "MAIN,P-1,,3,\n"))).GetProperty("rows")[0];

        Assert.Equal(["inventory.opening_row_characteristic_required", "inventory.opening_row_cost"], Texts(row, "errors", "code"));
    }

    /// <summary>Beside pieces without a value no value is booked, whichever the row will name, so it needs no cost.</summary>
    [Fact]
    public async Task A_row_without_its_value_needs_no_cost_beside_pieces_that_have_none()
    {
        await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await LoadedAsync(await ApplyFileAsync(Header + "MAIN,P-1,10,10\n"));
        await KeepValuesAsync(product);

        var row = (await LoadedAsync(await CheckFileAsync(ValueHeader + "MAIN,P-1,,3,\n"))).GetProperty("rows")[0];

        Assert.Equal(["inventory.opening_row_characteristic_required"], Texts(row, "errors", "code"));
    }

    [Fact]
    public async Task A_value_is_not_added_beside_pieces_that_have_none()
    {
        await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await LoadedAsync(await ApplyFileAsync(Header + "MAIN,P-1,5,10\n"));
        await KeepValuesAsync(product);

        var preview = await LoadedAsync(await CheckFileAsync(ValueHeader + "MAIN,P-1,Ag,8,10\n"));
        var loaded = await LoadedAsync(await ApplyFileAsync(ValueHeader + "MAIN,P-1,Ag,8,10\n"));

        Assert.Equal(["no_value"], Texts(preview, "rows", "outcome"));
        Assert.Equal(1, loaded.GetProperty("counts").GetProperty("notBooked").GetInt32());
        Assert.Empty(loaded.GetProperty("documents").EnumerateArray());
        Assert.Empty(await ValuesAsync());
    }

    [Fact]
    public async Task A_later_file_adds_to_each_value_what_it_has_more_and_lists_the_values_it_leaves_out()
    {
        await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await KeepValuesAsync(product);
        var loaded = await LoadedAsync(await LoadOnAsync(ValueHeader + "MAIN,P-1,Ag,5,10\nMAIN,P-1,Qara,3,10\n", _today));
        var first = loaded.GetProperty("documents")[0].GetProperty("id").GetGuid();
        var later = await NextDayAsync();
        const string File = ValueHeader + "MAIN,P-1,Ag,8,10\nMAIN,P-1,Boz,2,10\n";

        var preview = await LoadedAsync(await SendFileAsync("import", System.Text.Encoding.UTF8.GetBytes(File), "text/csv", asOf: later));

        Assert.Equal(["new", "new"], Texts(preview, "rows", "outcome"));
        Assert.Equal([3m, 2m], Figures(preview, "toAdd"));

        // Ag was loaded before; Boz never was, so there is nothing of it to count again.
        var rows = preview.GetProperty("rows");
        Assert.Equal(first, rows[0].GetProperty("priorOpening").GetProperty("documentId").GetGuid());
        Assert.False(rows[1].TryGetProperty("priorOpening", out _));
        Assert.Equal(1, preview.GetProperty("notInFileCount").GetInt32());
        var left = Assert.Single(preview.GetProperty("notInFile").EnumerateArray());
        Assert.Equal(
            ("P-1", "Qara", 3m),
            (left.GetProperty("productCode").GetString(), left.GetProperty("characteristic").GetString(), Number(left, "quantity")));

        await LoadedAsync(await LoadOnAsync(File, later));

        Assert.Equal(["-|0", "Ag|8", "Boz|2", "Qara|3"], await ValuePartsAsync(product));
    }

    [Fact]
    public async Task The_next_file_of_a_day_adds_another_value_of_a_product_and_asks_nothing()
    {
        await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await KeepValuesAsync(product);
        await LoadedAsync(await ApplyFileAsync(ValueHeader + "MAIN,P-1,Ag,5,10\n"));
        const string Next = ValueHeader + "MAIN,P-1,Qara,3,10\n";

        var preview = await LoadedAsync(await CheckFileAsync(Next));

        Assert.Equal(["new"], Texts(preview, "rows", "outcome"));
        Assert.False(preview.GetProperty("rows")[0].TryGetProperty("priorOpening", out _));
        Assert.Equal(0, preview.GetProperty("notInFileCount").GetInt32());

        await LoadedAsync(await ApplyFileAsync(Next));

        Assert.Equal(["-|0", "Ag|5", "Qara|3"], await ValuePartsAsync(product));
    }

    [Fact]
    public async Task A_value_of_a_product_opened_without_one_names_that_opening()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var loaded = await LoadedAsync(await ApplyFileAsync(Header + "MAIN,P-1,5,10\n"));
        var first = loaded.GetProperty("documents")[0].GetProperty("id").GetGuid();
        await IssueAsync(main, product, "5");
        await KeepValuesAsync(product);
        var later = await NextDayAsync();

        var preview = await LoadedAsync(await SendFileAsync(
            "import", System.Text.Encoding.UTF8.GetBytes(ValueHeader + "MAIN,P-1,Ag,5,10\n"), "text/csv", asOf: later));

        // The five that were sold may have been these.
        Assert.Equal(["new"], Texts(preview, "rows", "outcome"));
        Assert.Equal(first, preview.GetProperty("rows")[0].GetProperty("priorOpening").GetProperty("documentId").GetGuid());
    }

    [Fact]
    public async Task The_check_marks_only_the_rows_for_which_the_load_would_make_a_value()
    {
        await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var plain = await ProductAsync(_company, "P-2");
        await LoadedAsync(await ApplyFileAsync(Header + "MAIN,P-2,5,10\n"));
        await KeepValuesAsync(product);
        await KeepValuesAsync(plain);
        await LoadedAsync(await ApplyFileAsync(ValueHeader + "MAIN,P-1,Ag,5,10\n"));

        // Ag of P-1 is there; Qara is added; Boz has no pieces; P-2 has pieces without a value, so its row is not booked.
        const string File = ValueHeader + "MAIN,P-1,ag,5,10\nMAIN,P-1,Qara,3,10\nMAIN,P-1,Boz,0,10\nMAIN,P-2,Ag,8,10\n";

        var preview = await LoadedAsync(await CheckFileAsync(File));

        Assert.Equal(["existing", "new", "empty", "no_value"], Texts(preview, "rows", "outcome"));
        Assert.Equal([false, true, false, false], Marked(preview));

        await LoadedAsync(await ApplyFileAsync(File));
        var after = await LoadedAsync(await CheckFileAsync(File));

        Assert.Equal(["Ag", "Qara"], await ValuesAsync());
        Assert.Equal([false, false, false, false], Marked(after));

        static IEnumerable<bool> Marked(JsonElement preview) =>
            preview.GetProperty("rows").EnumerateArray()
                .Select(row => row.TryGetProperty("newCharacteristic", out var mark) && mark.GetBoolean());
    }

    [Fact]
    public async Task The_template_of_a_company_with_values_has_their_column_and_loads()
    {
        await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await KeepValuesAsync(product);

        var response = await _company.Client.GetAsync($"{Route}/import/template?language=az", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct)));
        var sheet = workbook.Worksheet(1);
        Assert.Equal(
            ["Anbar", "Kod", "Seriya", "Miqdar", "Maya dəyəri (ƏDV-siz)", "Ad"],
            sheet.Row(1).CellsUsed().Select(cell => cell.GetString()));
        sheet.Cell(2, 1).Value = "MAIN";
        sheet.Cell(2, 2).Value = "P-1";
        sheet.Cell(2, 3).Value = "Ag";
        sheet.Cell(2, 4).Value = 2;
        sheet.Cell(2, 5).Value = 10;

        var loaded = await LoadedAsync(await SendFileAsync("import/apply", Saved(workbook), XlsxType));

        Assert.Equal(1, loaded.GetProperty("counts").GetProperty("new").GetInt32());
        Assert.Equal(["Ag"], await ValuesAsync());
    }

    /// <summary>The company keeps series and this product has them; no route sets either yet.</summary>
    private async Task KeepValuesAsync(Guid product)
    {
        await using var owner = await OwnerAsync();
        var tenant = _company.Tenant.Value;
        await TestDatabase.ExecuteAsync(
            owner,
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_characteristics) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{tenant}', false, true) ON CONFLICT (tenant_id) DO UPDATE SET use_characteristics = true",
            Ct);
        await TestDatabase.ExecuteAsync(owner, $"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'", Ct);
    }

    private async Task<List<string>> ValuesAsync()
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(
            owner,
            $"""SELECT value FROM catalog.product_characteristics WHERE tenant_id = '{_company.Tenant.Value}' ORDER BY value COLLATE "C" """,
            Ct);
    }

    private async Task<List<string>> ValuePartsAsync(Guid product)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(
            owner,
            $"""
            SELECT coalesce(value.value, '-') || '|' || trim_scale(part.quantity)::text
              FROM inventory.stock_balance_parts AS part
              LEFT JOIN catalog.product_characteristics AS value ON value.id = part.characteristic_id
             WHERE part.tenant_id = '{_company.Tenant.Value}' AND part.product_id = '{product}'
             ORDER BY value.value COLLATE "C" NULLS FIRST
            """,
            Ct);
    }
}
