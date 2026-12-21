using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// The Group column of the customer, supplier and product exports holds the group's name, never its internal id, and is
/// empty for a record without a group, in the CSV and in the XLSX alike.
/// </summary>
public sealed class GroupExportTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"group-export-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData("customer")]
    [InlineData("supplier")]
    public async Task A_party_export_shows_the_group_name(string entity)
    {
        var group = await CreateGroupAsync("/api/parties/groups", "Wholesale buyers");
        var grouped = await CreateRecordAsync(entity, new Dictionary<string, object?> { ["name"] = "Kiosk", ["country"] = "PL", ["group"] = group.ToString() });
        var loose = await CreateRecordAsync(entity, new Dictionary<string, object?> { ["name"] = "Stall", ["country"] = "PL" });

        await AssertGroupColumnAsync(entity, group, grouped, loose, "Wholesale buyers");
    }

    [Fact]
    public async Task A_product_export_shows_the_group_name()
    {
        var group = await CreateGroupAsync("/api/catalog/product-groups", "Fruit");
        var grouped = await CreateRecordAsync("product", Product("F-1", group));
        var loose = await CreateRecordAsync("product", Product("L-1", null));

        await AssertGroupColumnAsync("product", group, grouped, loose, "Fruit");
    }

    private async Task AssertGroupColumnAsync(string entity, Guid group, Guid grouped, Guid loose, string name)
    {
        var csv = await _harness.Client.GetAsync($"/api/metadata/records/{entity}/export?format=csv", Ct);
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var lines = Encoding.UTF8.GetString((await csv.Content.ReadAsByteArrayAsync(Ct))[3..])
            .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(','))
            .ToList();
        var column = Array.IndexOf(lines[0], "Group");
        Assert.True(column > 0, string.Join(',', lines[0]));
        Assert.Equal(name, Assert.Single(lines, line => line[0] == grouped.ToString())[column]);
        Assert.Equal(string.Empty, Assert.Single(lines, line => line[0] == loose.ToString())[column]);
        Assert.DoesNotContain(lines, line => line.Contains(group.ToString()));

        var xlsx = await _harness.Client.GetAsync($"/api/metadata/records/{entity}/export?format=xlsx", Ct);
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        using var stream = new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync(Ct));
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);
        var header = sheet.Row(1).CellsUsed().Single(cell => cell.GetString() == "Group").Address.ColumnNumber;
        var rows = sheet.RowsUsed().Skip(1).ToList();
        Assert.Equal(name, rows.Single(row => row.Cell(1).GetString() == grouped.ToString()).Cell(header).GetString());
        Assert.Equal(string.Empty, rows.Single(row => row.Cell(1).GetString() == loose.ToString()).Cell(header).GetString());
    }

    private async Task<Guid> CreateGroupAsync(string path, string name)
    {
        var response = await _harness.PostJsonAsync(path, new { name, parentId = (Guid?)null });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateRecordAsync(string entity, Dictionary<string, object?> data)
    {
        var response = await _harness.PostJsonAsync($"/api/metadata/records/{entity}", new { data });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static Dictionary<string, object?> Product(string code, Guid? group)
    {
        var data = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["name"] = "Widget",
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = "23",
        };
        if (group is { } id)
        {
            data["group"] = id.ToString();
        }

        return data;
    }
}
