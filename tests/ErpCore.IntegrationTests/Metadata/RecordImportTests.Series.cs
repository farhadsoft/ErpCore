using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>The column "Kept by series" of a product file (ERPCO-1099): it marks a new product and never changes one that is there.</summary>
public sealed partial class RecordImportTests
{
    [Fact]
    public async Task A_new_product_is_kept_by_series_when_its_row_says_so()
    {
        var browser = await host.CompanyAsync();
        await SeriesAsync(browser, on: true);
        const string File = "Kod,Ad,Seriya üzrə uçot\nS-1,Boya,bəli\nS-2,Kabel,xeyr\nS-3,Rozetka,\n";

        var checkedFile = await ImportTestHost.ImportAsync(browser, "product", File, apply: false);
        Assert.Equal(["new", "new", "new"], checkedFile.Outcomes);
        var applied = await ImportTestHost.ImportAsync(browser, "product", File, apply: true);

        Assert.True(applied.Status == 200, applied.Body);
        Assert.Equal(["created", "created", "created"], applied.Outcomes);
        Assert.Equal([("S-1", true), ("S-2", false), ("S-3", false)], await MarksAsync(browser));

        // The mark is the card's own, not a value of the record.
        Assert.All(
            await ImportTestHost.RecordsAsync(browser, "product"),
            record => Assert.False(record.GetProperty("data").TryGetProperty("kept_by_series", out _)));
    }

    [Fact]
    public async Task A_row_that_cannot_be_kept_by_series_is_bad_and_says_why()
    {
        var browser = await host.CompanyAsync();
        const string File = "Kod,Ad,Növ,Vahid,Seriya üzrə uçot\nS-1,Boya,,vedrə,bəli\nS-2,Çatdırılma,Xidmət,,bəli\nS-3,Kabel,,,hə\nS-4,Lampa,,,xeyr\n";

        var off = await ImportTestHost.ImportAsync(browser, "product", File, apply: true);
        await SeriesAsync(browser, on: true);
        var on = await ImportTestHost.ImportAsync(browser, "product", File, apply: false);

        // Everything that is wrong with a row is said at once.
        Assert.Equal(422, off.Status);
        Assert.Equal(["kept_by_series:inventory.characteristics_off", "unit:catalog.unit_invalid"], off.Errors(0).Order(StringComparer.Ordinal));
        Assert.Equal(["kept_by_series:catalog.kind_tracks_characteristic"], off.Errors(1));
        Assert.Equal(["kept_by_series:metadata.record_invalid"], off.Errors(2));
        Assert.Empty(off.Errors(3));
        Assert.Empty(await ImportTestHost.NamesAsync(browser, "product"));

        Assert.Equal(["unit:catalog.unit_invalid"], on.Errors(0));
        Assert.Equal(["kept_by_series:catalog.kind_tracks_characteristic"], on.Errors(1));
        var word = Assert.Single(on.Rows[2].GetProperty("errors").EnumerateArray());
        Assert.Equal((5, "hə"), (word.GetProperty("column").GetInt32(), word.GetProperty("typed").GetString()));
        Assert.Equal(["yes", "no"], word.GetProperty("allowed").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact]
    public async Task A_product_that_is_there_keeps_its_mark_and_the_row_says_so()
    {
        var browser = await host.CompanyAsync();
        await SeriesAsync(browser, on: true);
        var made = await ImportTestHost.ImportAsync(
            browser, "product", "Kod,Ad,Seriya üzrə uçot\nS-1,Boya,bəli\nS-2,Kabel,xeyr\nS-3,Lampa,xeyr\n", apply: true);
        Assert.Equal(["created", "created", "created"], made.Outcomes);
        const string Other = "Kod,Ad,Seriya üzrə uçot\nS-1,Boya,xeyr\nS-2,Kabel,bəli\nS-3,Lampa,\nS-4,Açar,bəli\n";

        var preview = await ImportTestHost.ImportAsync(browser, "product", Other, apply: false);
        var applied = await ImportTestHost.ImportAsync(browser, "product", Other, apply: true);

        Assert.Equal(["existing", "existing", "existing", "new"], preview.Outcomes);
        Assert.Equal(["skipped", "skipped", "skipped", "created"], applied.Outcomes);
        string[] said = ["kept_by_series:3:catalog.series_mark_unchanged"];
        Assert.All(new[] { preview, applied }, report => Assert.Equal([said, said, [], []], report.Rows.Select(Warned)));
        Assert.Equal([("S-1", true), ("S-2", false), ("S-3", false), ("S-4", true)], await MarksAsync(browser));

        static string[] Warned(JsonElement row) =>
        [
            .. row.GetProperty("warnings").EnumerateArray().Select(warning =>
                $"{warning.GetProperty("field").GetString()}:{warning.GetProperty("column").GetInt32()}:{warning.GetProperty("code").GetString()}"),
        ];
    }

    /// <summary>The row may leave the kind out, so it is the stored product that says it is a service.</summary>
    [Fact]
    public async Task A_service_that_is_there_is_not_sent_to_its_card_for_the_mark()
    {
        var browser = await host.CompanyAsync();
        await SeriesAsync(browser, on: true);
        var made = await ImportTestHost.ImportAsync(browser, "product", "Kod,Ad,Növ\nS-1,Çatdırılma,Xidmət\n", apply: true);
        Assert.Equal(["created"], made.Outcomes);

        var again = await ImportTestHost.ImportAsync(browser, "product", "Kod,Ad,Seriya üzrə uçot\nS-1,Çatdırılma,bəli\n", apply: true);

        Assert.Equal(["skipped"], again.Outcomes);
        var warning = Assert.Single(again.Rows[0].GetProperty("warnings").EnumerateArray());
        Assert.Equal("catalog.kind_tracks_characteristic", warning.GetProperty("code").GetString());
    }

    /// <summary>The switch is asked again by the save, so a product is not marked in a company that has just stopped keeping series.</summary>
    [Fact]
    public async Task A_switch_turned_off_while_the_file_loads_fails_the_marked_row_only()
    {
        var browser = await host.CompanyAsync();
        await SeriesAsync(browser, on: true);
        host.BeforeCreate = async _ =>
        {
            host.BeforeCreate = null;
            await SeriesAsync(browser, on: false);
        };

        var applied = await ImportTestHost.ImportAsync(browser, "product", "Kod,Ad,Seriya üzrə uçot\nS-1,Boya,bəli\nS-2,Kabel,\n", apply: true);

        Assert.Equal(["failed", "created"], applied.Outcomes);
        Assert.Equal(["kept_by_series:inventory.characteristics_off"], applied.Errors(0));
        Assert.Equal([("S-2", false)], await MarksAsync(browser));
    }

    [Fact]
    public async Task The_record_api_does_not_take_the_files_column()
    {
        var browser = await host.CompanyAsync();
        await SeriesAsync(browser, on: true);

        var refused = await BffHarness.PostJsonAsync(
            browser,
            "/api/metadata/records/product",
            new { data = new { code = "S-1", name = "Boya", kind = "goods", unit = "C62", vatRate = "18", kept_by_series = true } });

        Assert.False(refused.IsSuccessStatusCode);
        Assert.Contains("kept_by_series", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Empty(await ImportTestHost.NamesAsync(browser, "product"));
    }

    private static async Task SeriesAsync(HttpClient browser, bool on)
    {
        var saved = await BffHarness.PutJsonAsync(browser, "/api/inventory/settings", new { allowNegativeStock = false, useCharacteristics = on });
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>Every product's code and whether its card says it is kept by series, sorted by code.</summary>
    private static async Task<IReadOnlyList<(string Code, bool Marked)>> MarksAsync(HttpClient browser)
    {
        var marks = new List<(string Code, bool Marked)>();
        foreach (var record in await ImportTestHost.RecordsAsync(browser, "product"))
        {
            var card = await browser.GetStringAsync($"/api/catalog/products/{record.GetProperty("id").GetGuid()}/characteristic-tracking", Ct);
            marks.Add((record.GetProperty("data").GetProperty("code").GetString()!, BffHarness.Json(card).GetProperty("isTracked").GetBoolean()));
        }

        return [.. marks.OrderBy(mark => mark.Code, StringComparer.Ordinal)];
    }
}
