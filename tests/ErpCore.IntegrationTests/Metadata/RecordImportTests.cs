using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.Infrastructure.Import;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Parties.Contracts;
using Microsoft.Extensions.Logging;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// Products, customers and suppliers from a file (<c>POST /api/metadata/records/{entity}/import</c>), over HTTP and with the application's database
/// role: a check that writes nothing, a load that saves all or nothing bad, and a file that can be loaded again.
/// </summary>
public sealed partial class RecordImportTests(PostgresFixture postgres, ImportTestHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<ImportTestHost>
{
    private const string TwoProducts = "Kod,Ad,Vahid\nA-1,Kabel,Metr\nA-2,Rozetka,\n";

    private const string ThreeCustomers = "Ad,VÖEN,Telefon\nAlfa MMC,1234567890,\nVeli,,050 111 22 33\nBeta MMC,2234567890,\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_preview_lists_every_row_and_writes_nothing()
    {
        var browser = await host.CompanyAsync();

        var preview = await ImportTestHost.ImportAsync(browser, "product", TwoProducts, apply: false);

        Assert.Equal(200, preview.Status);
        Assert.False(preview["applied"].GetBoolean());
        Assert.Equal(["new", "new"], preview.Outcomes);
        Assert.Equal(2, preview["counts"].GetProperty("new").GetInt32());
        Assert.Equal(2, preview["counts"].GetProperty("total").GetInt32());
        Assert.Equal(2, preview.Rows[0].GetProperty("number").GetInt32());
        Assert.Equal("Kabel", preview.Rows[0].GetProperty("name").GetString());
        Assert.Equal("A-1", preview.Rows[0].GetProperty("key").GetString());
        Assert.Empty(await ImportTestHost.NamesAsync(browser, "product"));
    }

    [Fact]
    public async Task An_apply_creates_the_rows_with_the_companys_defaults()
    {
        var browser = await host.CompanyAsync();

        var applied = await ImportTestHost.ImportAsync(browser, "product", TwoProducts, apply: true);

        Assert.Equal(200, applied.Status);
        Assert.True(applied["applied"].GetBoolean());
        Assert.Equal(["created", "created"], applied.Outcomes);
        var records = (await ImportTestHost.RecordsAsync(browser, "product"))
            .ToDictionary(record => record.GetProperty("data").GetProperty("code").GetString()!, record => record.GetProperty("data"));
        Assert.Equal("MTR", records["A-1"].GetProperty("unit").GetString());
        Assert.Equal("C62", records["A-2"].GetProperty("unit").GetString());
        Assert.Equal("goods", records["A-2"].GetProperty("kind").GetString());
        Assert.Equal("18", records["A-2"].GetProperty("vatRate").GetString());
        Assert.True(records["A-2"].GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task A_customer_row_is_completed_from_the_company_and_its_tax_id()
    {
        var browser = await host.CompanyAsync();

        Assert.Equal(["created", "created", "created"], (await ImportTestHost.ImportAsync(browser, "customer", ThreeCustomers, apply: true)).Outcomes);

        var records = (await ImportTestHost.RecordsAsync(browser, "customer"))
            .ToDictionary(record => record.GetProperty("data").GetProperty("name").GetString()!, record => record.GetProperty("data"));
        Assert.All(records.Values, data => Assert.Equal("AZ", data.GetProperty("country").GetString()));
        Assert.Equal("legal", records["Alfa MMC"].GetProperty("kind").GetString());
        Assert.Equal("individual", records["Veli"].GetProperty("kind").GetString());
    }

    /// <summary>A message context sends the messages of its first save only, so every row needs one of its own.</summary>
    [Fact]
    public async Task Every_created_customer_announces_itself()
    {
        var browser = await host.CompanyAsync();

        var tracked = await host.Harness.TrackedAsync(() => ImportTestHost.ImportAsync(browser, "customer", ThreeCustomers, apply: true));

        var announced = tracked.Received.MessagesOf<PartyCreated>().Select(party => party.PartyId);
        var created = (await ImportTestHost.RecordsAsync(browser, "customer")).Select(record => record.GetProperty("id").GetGuid());
        Assert.Equal(created.Order(), announced.Order());
    }

    [Fact]
    public async Task One_bad_row_saves_none()
    {
        var browser = await host.CompanyAsync();
        const string File = "Kod,Ad,Vahid\nA-1,Kabel,Metr\nA-2,Rozetka,vedrə\n,Adsız,\n";

        var preview = await ImportTestHost.ImportAsync(browser, "product", File, apply: false);
        var applied = await ImportTestHost.ImportAsync(browser, "product", File, apply: true);

        Assert.Equal(["new", "invalid", "invalid"], preview.Outcomes);
        Assert.Equal((422, "metadata.import_rows_invalid"), (applied.Status, applied.Code));
        Assert.Equal(["new", "invalid", "invalid"], applied.Outcomes);
        Assert.Equal(["unit:catalog.unit_invalid"], applied.Errors(1));
        var unit = applied.Rows[1].GetProperty("errors")[0];
        Assert.Equal((3, "vedrə"), (unit.GetProperty("column").GetInt32(), unit.GetProperty("typed").GetString()));
        Assert.Equal(
            ["C62", "KGM", "GRM", "LTR", "MTR", "MTK", "HUR", "DAY", "SET", "KMT", "XBX", "XPK", "XRO"],
            unit.GetProperty("allowed").EnumerateArray().Select(value => value.GetString()));
        Assert.False(applied.Rows[2].GetProperty("errors")[0].TryGetProperty("allowed", out _));
        Assert.Equal(["code:metadata.record_invalid"], applied.Errors(2));
        Assert.Empty(await ImportTestHost.NamesAsync(browser, "product"));
    }

    /// <summary>A shop's file with goods by the box, the pack and the roll is loaded with those units (ERPCO-1080, ERPCO-1107).</summary>
    [Fact]
    public async Task Goods_sold_by_the_box_and_by_the_pack_are_loaded()
    {
        var browser = await host.CompanyAsync();

        var goods = await ImportTestHost.ImportAsync(
            browser, "product", "Kod,Ad,Vahid\nB-1,Yumurta,qutu\nB-2,Çay,paket\nB-3,Tea,Box\nB-4,Rice,pack\nB-5,Кабель,рул.\nB-6,Плівка,упаков\n", apply: true);

        Assert.True(goods.Status == 200, goods.Body);
        Assert.Equal(["created", "created", "created", "created", "created", "created"], goods.Outcomes);
        Assert.Equal(
            ["B-1 XBX", "B-2 XPK", "B-3 XBX", "B-4 XPK", "B-5 XRO", "B-6 XPK"],
            (await ImportTestHost.RecordsAsync(browser, "product")).Select(item => item.GetProperty("data"))
                .Select(data => $"{data.GetProperty("code").GetString()} {data.GetProperty("unit").GetString()}").Order(StringComparer.Ordinal));
    }

    /// <summary>The columns and the units as other programs write them (ERPCO-957).</summary>
    [Fact]
    public async Task The_file_of_another_program_is_loaded_as_it_is()
    {
        var browser = await host.CompanyAsync();

        var goods = await ImportTestHost.ImportAsync(
            browser, "product", "Kod,Adı,Ölçü vahidi,Qrup\n00001,Çörək,əd,Ərzaq\n00002,Alma,kq,Ərzaq\n00003,Süd,lt,\n00004,Parça,m,\n", apply: true);
        var customers = await ImportTestHost.ImportAsync(browser, "customer", "Alıcı,VÖEN,Tel.\nAlfa MMC,1234567890,050 111 22 33\n", apply: true);

        Assert.True(goods.Status == 200, goods.Body);
        Assert.Equal(
            ["00001 Çörək C62", "00002 Alma KGM", "00003 Süd LTR", "00004 Parça MTR"],
            (await ImportTestHost.RecordsAsync(browser, "product"))
                .Select(record => record.GetProperty("data"))
                .Select(data => $"{data.GetProperty("code").GetString()} {data.GetProperty("name").GetString()} {data.GetProperty("unit").GetString()}")
                .Order(StringComparer.Ordinal));
        Assert.True(customers.Status == 200, customers.Body);
        Assert.Equal(["Alfa MMC"], await ImportTestHost.NamesAsync(browser, "customer"));
    }

    [Theory]
    [InlineData("product", TwoProducts, "A-3,Lampa,\n")]
    [InlineData("customer", ThreeCustomers, "Qamma,,\n")]
    public async Task The_same_file_again_creates_only_what_is_missing(string entity, string file, string more)
    {
        var browser = await host.CompanyAsync();
        await ImportTestHost.ImportAsync(browser, entity, file, apply: true);
        var before = await ImportTestHost.NamesAsync(browser, entity);

        var again = await ImportTestHost.ImportAsync(browser, entity, file, apply: true);
        var preview = await ImportTestHost.ImportAsync(browser, entity, file, apply: false);
        var longer = await ImportTestHost.ImportAsync(browser, entity, file + more, apply: true);

        Assert.Equal(200, again.Status);
        Assert.All(again.Outcomes, outcome => Assert.Equal("skipped", outcome));
        Assert.All(preview.Outcomes, outcome => Assert.Equal("existing", outcome));
        Assert.Equal("created", longer.Outcomes[^1]);
        Assert.Equal(1, longer["counts"].GetProperty("created").GetInt32());
        Assert.Equal(before.Count + 1, (await ImportTestHost.NamesAsync(browser, entity)).Count);
    }

    [Fact]
    public async Task A_customer_is_recognised_however_its_tax_id_name_and_phone_are_written()
    {
        var browser = await host.CompanyAsync();
        await ImportTestHost.ImportAsync(browser, "customer", ThreeCustomers, apply: true);

        var preview = await ImportTestHost.ImportAsync(
            browser, "customer", "Ad,VÖEN,Telefon\nBaşqa ad,123 456 7890,\nVELI,,(050) 111-22-33\nVeli,,050 999 99 99\n", apply: false);

        Assert.Equal(["existing", "existing", "new"], preview.Outcomes);
        Assert.NotEqual(Guid.Empty, preview.Rows[0].GetProperty("existing").GetProperty("id").GetGuid());
    }

    /// <summary>Capital İ and small i are one letter in Azerbaijani, and no general folding pairs them.</summary>
    [Theory]
    [InlineData("Nəsir", "NƏSİR")]
    [InlineData("Qızıl", "QIZIL")]
    public async Task A_name_in_capitals_is_the_same_customer(string saved, string written)
    {
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, "customer", new { name = saved, kind = "individual", country = "AZ" });

        var preview = await ImportTestHost.ImportAsync(browser, "customer", $"Ad\n{written}\n", apply: false);

        Assert.Equal(["existing"], preview.Outcomes);
    }

    /// <summary>One party is both: the file gives it the role it lacks and leaves its name, its phone and its first role as they are.</summary>
    [Theory]
    [InlineData("supplier", "customer")]
    [InlineData("customer", "supplier")]
    public async Task A_party_of_the_other_role_with_the_tax_id_gets_the_role_and_nothing_else(string entity, string other)
    {
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, other, new { name = "Alfa Ticarət", taxId = "1234567890", phone = "0501112233", kind = "legal", country = "AZ" });
        const string file = "Ad,VÖEN,Telefon\nAlfa MMC,1234567890,0559998877\nBeta MMC,2234567890,\n";

        var preview = await ImportTestHost.ImportAsync(browser, entity, file, apply: false);

        Assert.Equal(["role", "new"], preview.Outcomes);
        Assert.Equal(1, preview["counts"].GetProperty("role").GetInt32());
        Assert.Equal("Alfa Ticarət", preview.Rows[0].GetProperty("existingName").GetString());
        Assert.Empty(await ImportTestHost.NamesAsync(browser, entity));

        var applied = await ImportTestHost.ImportAsync(browser, entity, file, apply: true);

        Assert.Equal(["roleAdded", "created"], applied.Outcomes);
        Assert.Equal(1, applied["counts"].GetProperty("roleAdded").GetInt32());
        Assert.Equal(["Alfa Ticarət", "Beta MMC"], await ImportTestHost.NamesAsync(browser, entity));
        var before = Assert.Single(await ImportTestHost.RecordsAsync(browser, other));
        var after = (await ImportTestHost.RecordsAsync(browser, entity)).Single(record => record.GetProperty("data").GetProperty("name").GetString() == "Alfa Ticarət");
        Assert.Equal(before.GetProperty("id").GetGuid(), after.GetProperty("id").GetGuid());
        Assert.Contains("50", after.GetProperty("data").GetProperty("phone").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("9998877", after.GetProperty("data").GetProperty("phone").GetString()!.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(["existing", "existing"], (await ImportTestHost.ImportAsync(browser, entity, file, apply: false)).Outcomes);
    }

    [Fact]
    public async Task A_role_someone_else_gives_while_the_file_loads_is_skipped()
    {
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, "customer", new { name = "Alfa MMC", taxId = "1234567890", kind = "legal", country = "AZ" });
        var party = Assert.Single(await ImportTestHost.RecordsAsync(browser, "customer")).GetProperty("id").GetGuid();
        host.BeforeJoin = async () =>
        {
            host.BeforeJoin = null;
            var granted = await BffHarness.PostJsonAsync(browser, $"/api/parties/{party}/roles", new { role = "supplier" });
            Assert.True(granted.IsSuccessStatusCode, await granted.Content.ReadAsStringAsync(Ct));
        };

        var applied = await ImportTestHost.ImportAsync(browser, "supplier", "Ad,VÖEN\nAlfa MMC,1234567890\n", apply: true);

        Assert.Equal(["skipped"], applied.Outcomes);
    }

    /// <summary>A name and a phone do not say that two cards are one party, so the supplier gets a card of its own.</summary>
    [Fact]
    public async Task A_supplier_without_a_tax_id_is_new_beside_a_customer_of_its_name()
    {
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, "customer", new { name = "Veli", phone = "0501112233", kind = "individual", country = "AZ" });

        var applied = await ImportTestHost.ImportAsync(browser, "supplier", "Ad,Telefon\nVeli,050 111 22 33\n", apply: true);

        Assert.Equal(["created"], applied.Outcomes);
        Assert.Equal(["Veli"], await ImportTestHost.NamesAsync(browser, "customer"));
    }

    /// <summary>
    /// The row stays a card of its own, but it names the card of the other role it looks like (decision 225). Not where the row has a
    /// tax ID, another phone, or a card of its own role already.
    /// </summary>
    [Theory]
    [InlineData("customer", "supplier")]
    [InlineData("supplier", "customer")]
    public async Task A_row_without_a_tax_id_names_the_card_of_the_other_role_it_looks_like(string has, string loads)
    {
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, has, new { name = "Veli", phone = "0501112233", kind = "individual", country = "AZ" });
        await CreateAsync(browser, has, new { name = "Aysel", kind = "individual", country = "AZ" });
        await CreateAsync(browser, has, new { name = "Nigar", kind = "individual", country = "AZ" });
        await CreateAsync(browser, has, new { name = "Orxan", kind = "individual", country = "AZ" });
        await CreateAsync(browser, loads, new { name = "Orxan", kind = "individual", country = "AZ" });
        const string File = "Ad,Telefon,VÖEN\nveli,050 111 22 33,\nAysel,,\nVeli,0509998877,\nNigar,,1234567890\nOrxan,,\n";

        var preview = await ImportTestHost.ImportAsync(browser, loads, File, apply: false);
        var applied = await ImportTestHost.ImportAsync(browser, loads, File, apply: true);

        Assert.Equal(["new", "new", "new", "new", "existing"], preview.Outcomes);
        Assert.Equal(["created", "created", "created", "created", "skipped"], applied.Outcomes);
        foreach (var answer in new[] { preview, applied })
        {
            Assert.Equal(["Veli/0501112233", "Aysel/", "", "", ""], answer.Rows.Select(Card));
        }

        static string Card(JsonElement row) =>
            row.TryGetProperty("warnings", out var warnings) && warnings.ValueKind == JsonValueKind.Array && warnings.GetArrayLength() > 0
                ? $"{warnings[0].GetProperty("card").GetProperty("name").GetString()}/{warnings[0].GetProperty("card").GetProperty("phone").GetString()}"
                : string.Empty;
    }

    /// <summary>
    /// For the notice alone +994 50 and 050 are one phone (ERPCO-1086): the row is still a new card, and is told to write the phone as
    /// the card does, because only then the next check finds it.
    /// </summary>
    [Theory]
    [InlineData("055 444 55 66", "+994 55 444 55 66", true)]
    [InlineData("+994 (0)55 444-55-66", "0554445566", true)]
    [InlineData("00994554445566", "994 55 444 55 66", true)]
    [InlineData("055 444 55 66", "055-444-55-66", false)]
    [InlineData("055 444 55 66", "+994 55 444 55 67", null)]
    [InlineData("055 444 55 66", "+48 55 444 55 66", null)]
    public async Task The_notice_knows_a_phone_with_and_without_the_country_code(string onCard, string inFile, bool? otherwise)
    {
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, "customer", new { name = "Veli", kind = "individual", country = "AZ", phone = onCard });
        var file = $"Ad,Telefon\nVeli,{inFile}\n";

        var preview = await ImportTestHost.ImportAsync(browser, "supplier", file, apply: false);

        Assert.Equal(["new"], preview.Outcomes);
        var cards = preview.Rows[0].GetProperty("warnings").EnumerateArray().Select(warning => warning.GetProperty("card")).ToList();
        Assert.Equal(otherwise is { } expected ? [(onCard, expected)] : [], cards.Select(card => (card.GetProperty("phone").GetString()!, card.GetProperty("writtenOtherwise").GetBoolean())));

        // What counts as a card the company has does not change: the phone is compared as it is written.
        var again = await ImportTestHost.ImportAsync(browser, "customer", file, apply: false);
        Assert.Equal([otherwise is false ? "existing" : "new"], again.Outcomes);
    }

    /// <summary>A row that writes the phone as the card does takes no notice away from one that writes it otherwise.</summary>
    [Fact]
    public async Task Both_forms_of_a_phone_in_one_file_are_told_of_the_card()
    {
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, "customer", new { name = "Veli", kind = "individual", country = "AZ", phone = "055 444 55 66" });

        var preview = await ImportTestHost.ImportAsync(browser, "supplier", "Ad,Telefon\nVeli,0554445566\nVeli,+994554445566\n", apply: false);

        Assert.Equal(["new", "new"], preview.Outcomes);
        Assert.Equal(
            [false, true],
            preview.Rows.SelectMany(row => row.GetProperty("warnings").EnumerateArray())
                .Select(warning => warning.GetProperty("card").GetProperty("writtenOtherwise").GetBoolean()));
    }

    /// <summary>
    /// A card of the file's own role with the phone in the other form is named, and nothing is merged (decision 230). It goes before a
    /// card of the other role: writing the phone as it does is enough to keep one card.
    /// </summary>
    [Theory]
    [InlineData("customer", "supplier")]
    [InlineData("supplier", "customer")]
    public async Task A_card_of_the_files_own_role_with_the_phone_in_the_other_form_is_named(string loads, string other)
    {
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, loads, new { name = "Veli", kind = "individual", country = "AZ", phone = "055 444 55 66" });
        await CreateAsync(browser, other, new { name = "Veli", kind = "individual", country = "AZ", phone = "+994554445566" });
        await CreateAsync(browser, loads, new { name = "Aysel", kind = "individual", country = "AZ", phone = "+994 50 111 22 33" });
        const string File = "Ad,Telefon,VÖEN\nveli,+994 55 444 55 66,\nVeli,0554445566,\nAysel,050 111 22 33,\nVeli,+994 55 444 55 67,\nVeli,+994 (0)55 444 55 66,1234567890\n";

        var preview = await ImportTestHost.ImportAsync(browser, loads, File, apply: false);
        var applied = await ImportTestHost.ImportAsync(browser, loads, File, apply: true);

        Assert.Equal("existing", preview.Outcomes[1]);
        Assert.Equal("new", preview.Outcomes[0]);
        Assert.Equal("new", preview.Outcomes[2]);
        Assert.Equal("created", applied.Outcomes[0]);
        foreach (var answer in new[] { preview, applied })
        {
            Assert.Equal(["Veli/055 444 55 66", "", "Aysel/+994 50 111 22 33", "", ""], answer.Rows.Select(Own));
        }

        static string Own(JsonElement row) => string.Join(
            ';',
            row.GetProperty("warnings").EnumerateArray()
                .Where(warning => warning.GetProperty("code").GetString() is "parties.own_card_phone" or "parties.separate_card")
                .Select(warning => (warning.GetProperty("code").GetString() == "parties.own_card_phone" ? "" : "other role: ")
                    + $"{warning.GetProperty("card").GetProperty("name").GetString()}/{warning.GetProperty("card").GetProperty("phone").GetString()}"));
    }

    /// <summary>A card in use is named before one that is not, and a shop's retail buyer never: it cannot get the other role.</summary>
    [Fact]
    public async Task The_card_named_is_one_in_use_and_no_retail_buyer()
    {
        var browser = await host.CompanyAsync();
        // Switched off before the other card is made: it stands first in the table.
        using var old = await BffHarness.PostJsonAsync(
            browser, "/api/metadata/records/customer", new { data = new { name = "veli", kind = "individual", country = "AZ" } });
        Assert.True(old.IsSuccessStatusCode, await old.Content.ReadAsStringAsync(Ct));
        var card = await old.Content.ReadFromJsonAsync<JsonElement>(Ct);
        using var off = await BffHarness.PutJsonAsync(
            browser,
            $"/api/metadata/records/customer/{card.GetProperty("id").GetGuid()}",
            new { version = card.GetProperty("version").GetInt32(), data = new { name = "veli", kind = "individual", country = "AZ", isActive = false } });
        Assert.True(off.IsSuccessStatusCode, await off.Content.ReadAsStringAsync(Ct));
        await CreateAsync(browser, "customer", new { name = "Veli", kind = "individual", country = "AZ" });
        using var made = await BffHarness.PostJsonAsync(browser, "/api/inventory/warehouses", new { code = "SHOP", name = "Shop", isActive = true, kind = "shop" });
        Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync(Ct));
        var shop = (await made.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        using var offered = await BffHarness.PutJsonAsync(browser, $"/api/parties/retail-buyers/{shop}", new { offered = true });
        Assert.True(offered.IsSuccessStatusCode, await offered.Content.ReadAsStringAsync(Ct));
        var buyer = (await offered.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("name").GetString();

        var preview = await ImportTestHost.ImportAsync(browser, "supplier", $"Ad\nVELI\n\"{buyer}\"\n", apply: false);

        Assert.Equal(["new", "new"], preview.Outcomes);
        var warning = Assert.Single(preview.Rows[0].GetProperty("warnings").EnumerateArray());
        Assert.Equal("Veli", warning.GetProperty("card").GetProperty("name").GetString());
        Assert.Empty(preview.Rows[1].GetProperty("warnings").EnumerateArray());
    }

    /// <summary>
    /// A number cell with all the digits of the row's country has lost no zero, so it is the tax ID; a shorter one, in a number cell or
    /// as text, says how many digits it has and needs (decision 225). The country stands after the tax ID here.
    /// </summary>
    [Fact]
    public async Task A_tax_id_in_a_number_cell_is_read_when_it_has_all_its_digits()
    {
        var browser = await host.CompanyAsync();
        var file = ImportTestHost.Xlsx(sheet =>
        {
            object[][] rows =
            [
                ["Ad", "VÖEN", "Ölkə"],
                ["Alfa", 1234567890, ""],
                ["Beta", 123456789, ""],
                ["Qamma", "12345", ""],
                ["Delta", 123456789, "DE"],
                ["Epsilon", 12345678901, ""],
                ["Zeta", 1234567890.5, ""],
            ];
            for (var row = 0; row < rows.Length; row++)
            {
                for (var column = 0; column < rows[row].Length; column++)
                {
                    sheet.Cell(row + 1, column + 1).Value = XLCellValue.FromObject(rows[row][column], CultureInfo.InvariantCulture);
                }
            }
        });

        var preview = await ImportTestHost.ImportAsync(browser, "supplier", new ByteArrayContent(file), ImportFormats.XlsxContentType, apply: false);

        Assert.Equal(["new", "invalid", "invalid", "new", "invalid", "invalid"], preview.Outcomes);
        Assert.Equal("1234567890", preview.Rows[0].GetProperty("key").GetString());
        Assert.Equal(["taxId:metadata.import_cell_digits"], preview.Errors(1));
        Assert.Equal("123456789", preview.Rows[1].GetProperty("key").GetString());
        var error = preview.Rows[1].GetProperty("errors")[0];
        Assert.Equal(("123456789", 10), (error.GetProperty("typed").GetString(), error.GetProperty("needs").GetInt32()));
        Assert.Equal(["taxId:metadata.import_text_digits"], preview.Errors(2));
        Assert.Equal(["taxId:parties.tax_id_invalid"], preview.Errors(4));
        Assert.Equal(["taxId:metadata.import_cell_not_text"], preview.Errors(5));
    }

    /// <summary>A file without a kind column gives each new card a kind all the same, so the check shows it (decision 225).</summary>
    [Fact]
    public async Task The_check_shows_the_kind_a_new_card_gets()
    {
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, "supplier", new { name = "Orxan", kind = "individual", country = "AZ" });

        var preview = await ImportTestHost.ImportAsync(browser, "supplier", "Ad,VÖEN\nAlfa,1234567890\nVeli,\nOrxan,\n", apply: false);

        Assert.Equal(["legal", "individual", null], preview.Rows.Select(row => row.TryGetProperty("kind", out var kind) ? kind.GetString() : null));
    }

    [Fact]
    public async Task Two_customers_with_the_rows_name_and_phone_cannot_be_told_apart()
    {
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, "customer", new { name = "Veli", kind = "individual", country = "AZ" });
        await CreateAsync(browser, "customer", new { name = "veli", kind = "individual", country = "AZ" });

        var preview = await ImportTestHost.ImportAsync(browser, "customer", "Ad\nVeli\n", apply: false);

        Assert.Equal(["name:parties.match_ambiguous"], preview.Errors(0));
    }

    [Theory]
    [InlineData("product", "Kod,Ad\nA-1,Kabel\nA-2,Lampa\nA-1,Kabel 2\n")]
    [InlineData("customer", "Ad,VÖEN\nAlfa,1234567890\nBeta,\nAlfa 2,123 456 7890\n")]
    [InlineData("customer", "Ad,VÖEN\nAlfa,1234567890\nBeta,\nalfa,\n")]
    public async Task A_record_the_file_holds_twice_is_named_in_both_rows(string entity, string file)
    {
        var browser = await host.CompanyAsync();

        var preview = await ImportTestHost.ImportAsync(browser, entity, file, apply: false);

        Assert.Equal(["invalid", "new", "invalid"], preview.Outcomes);
        Assert.Equal([":metadata.import_duplicate_row"], preview.Errors(0));
        Assert.Equal([4], preview.Rows[0].GetProperty("errors")[0].GetProperty("rows").EnumerateArray().Select(row => row.GetInt32()));
        Assert.Equal([2], preview.Rows[2].GetProperty("errors")[0].GetProperty("rows").EnumerateArray().Select(row => row.GetInt32()));
    }

    /// <summary>A file of debts has a row per document: its rows of one party are one card (decision 226).</summary>
    [Theory]
    [InlineData("customer")]
    [InlineData("supplier")]
    public async Task Rows_of_one_party_make_one_card_when_the_file_is_one_of_documents(string entity)
    {
        const string File = "Ad,VÖEN,Telefon\nAlfa,1234567890,\nBeta,,0501112233\nAlfa,123 456 7890,\nbeta,,050 111 22 33\nalfa,,\nBeta,,0509998877\nVar,2234567890,\nVar,2234567890,\n";
        var browser = await host.CompanyAsync();
        await CreateAsync(browser, entity, new { name = "Var", taxId = "2234567890", kind = "legal", country = "AZ" });

        var preview = await ImportTestHost.ImportAsync(browser, entity, File, apply: false, "repeats=true");
        var applied = await ImportTestHost.ImportAsync(browser, entity, File, apply: true, "repeats=true");

        Assert.Equal(["2 new 2", "3 new 1", "7 new 0", "8 existing 1"], Repeated(preview));
        Assert.Equal(["2 created 2", "3 created 1", "7 created 0", "8 skipped 1"], Repeated(applied));
        Assert.Equal(["Alfa", "Beta", "Beta", "Var"], await ImportTestHost.NamesAsync(browser, entity));
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("supplier")]
    public async Task Two_names_under_one_tax_id_stay_an_error(string entity)
    {
        var browser = await host.CompanyAsync();

        var preview = await ImportTestHost.ImportAsync(
            browser, entity, "Ad,VÖEN\nAlfa,1234567890\nBeta,\nAlfa 2,1234567890\n", apply: false, "repeats=true");

        // Every row is listed, so none is counted as left out.
        Assert.Equal(["2 invalid 0", "3 new 0", "4 invalid 0"], Repeated(preview));
        Assert.Equal(["name:metadata.import_two_names"], preview.Errors(0));
        Assert.Equal(["name:metadata.import_two_names"], preview.Errors(2));
        var error = preview.Rows[0].GetProperty("errors")[0];
        Assert.Equal("1234567890", error.GetProperty("typed").GetString());
        Assert.Equal(["Alfa", "Alfa 2"], error.GetProperty("meant").EnumerateArray().Select(name => name.GetString()));
        Assert.Equal([4], error.GetProperty("rows").EnumerateArray().Select(row => row.GetInt32()));
    }

    [Fact]
    public async Task A_name_that_two_tax_ids_have_does_not_say_which_of_them_a_row_is()
    {
        var browser = await host.CompanyAsync();

        var preview = await ImportTestHost.ImportAsync(
            browser, "customer", "Ad,VÖEN\nAlfa,1234567890\nAlfa,2234567890\nAlfa,\n", apply: false, "repeats=true");

        Assert.Equal(["new", "new", "invalid"], preview.Outcomes);
        Assert.Equal(["taxId:metadata.import_tax_id_needed"], preview.Errors(2));
        Assert.Equal([2, 3], preview.Rows[2].GetProperty("errors")[0].GetProperty("rows").EnumerateArray().Select(row => row.GetInt32()));
    }

    [Fact]
    public async Task A_code_twice_in_a_file_of_products_stays_an_error()
    {
        var browser = await host.CompanyAsync();

        var preview = await ImportTestHost.ImportAsync(browser, "product", "Kod,Ad\nA-1,Kabel\nA-1,Kabel\n", apply: false, "repeats=true");

        Assert.Equal(["invalid", "invalid"], preview.Outcomes);
    }

    private static IEnumerable<string> Repeated(Answer answer) =>
        answer.Rows.Select(row =>
            $"{row.GetProperty("number")} {row.GetProperty("outcome").GetString()} {(row.TryGetProperty("repeats", out var repeats) ? repeats.GetInt32() : 0)}");

    [Fact]
    public async Task Another_companys_records_do_not_count()
    {
        var other = await host.CompanyAsync();
        await ImportTestHost.ImportAsync(other, "product", TwoProducts, apply: true);
        await ImportTestHost.ImportAsync(other, "customer", ThreeCustomers, apply: true);
        var browser = await host.CompanyAsync();

        Assert.Equal(["new", "new"], (await ImportTestHost.ImportAsync(browser, "product", TwoProducts, apply: false)).Outcomes);
        Assert.Equal(["new", "new", "new"], (await ImportTestHost.ImportAsync(browser, "customer", ThreeCustomers, apply: false)).Outcomes);
        Assert.Equal(["created", "created"], (await ImportTestHost.ImportAsync(browser, "product", TwoProducts, apply: true)).Outcomes);
        Assert.Equal(2, (await ImportTestHost.NamesAsync(other, "product")).Count);
    }

    /// <summary>The record appears after the file was checked and before its row is saved: the unique index refuses the row.</summary>
    [Theory]
    [InlineData("product", TwoProducts, "A-1")]
    [InlineData("customer", ThreeCustomers, "1234567890")]
    public async Task A_record_created_while_the_file_loads_is_skipped_and_the_rest_is_saved(string entity, string file, string key)
    {
        var browser = await host.CompanyAsync();
        host.BeforeCreate = async _ =>
        {
            host.BeforeCreate = null;
            await CreateAsync(browser, entity, entity == "product"
                ? new { code = key, name = "Əl ilə", kind = "goods", unit = "C62", vatRate = "18" }
                : new { name = "Əl ilə", taxId = key, kind = "legal", country = "AZ" });
        };

        var applied = await ImportTestHost.ImportAsync(browser, entity, file, apply: true);

        Assert.Equal(200, applied.Status);
        Assert.Equal("skipped", applied.Outcomes[0]);
        Assert.NotEqual(Guid.Empty, applied.Rows[0].GetProperty("existing").GetProperty("id").GetGuid());
        Assert.All(applied.Outcomes.Skip(1), outcome => Assert.Equal("created", outcome));
        Assert.Contains("Əl ilə", await ImportTestHost.NamesAsync(browser, entity));
    }

    [Fact]
    public async Task A_supplier_that_takes_the_tax_id_while_the_file_loads_fails_its_row_only()
    {
        var browser = await host.CompanyAsync();
        host.BeforeCreate = async _ =>
        {
            host.BeforeCreate = null;
            await CreateAsync(browser, "supplier", new { name = "Əl ilə", taxId = "1234567890", kind = "legal", country = "AZ" });
        };

        var applied = await ImportTestHost.ImportAsync(browser, "customer", ThreeCustomers, apply: true);

        Assert.Equal(["failed", "created", "created"], applied.Outcomes);
        Assert.Equal(["taxId:parties.exists_as_supplier"], applied.Errors(0));
    }

    /// <summary>The first import stands still inside its first save, so the others meet it for certain.</summary>
    [Fact]
    public async Task While_a_file_loads_another_apply_is_refused_and_so_is_any_other_file()
    {
        var browser = await host.CompanyAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.BeforeCreate = async _ =>
        {
            host.BeforeCreate = null;
            entered.SetResult();
            await leave.Task;
        };

        var first = ImportTestHost.ImportAsync(browser, "product", TwoProducts, apply: true);
        Answer second, preview;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromMinutes(1), Ct);
            second = await ImportTestHost.ImportAsync(browser, "product", TwoProducts, apply: true);
            preview = await ImportTestHost.ImportAsync(browser, "customer", ThreeCustomers, apply: false);
        }
        finally
        {
            leave.SetResult();
        }

        Assert.Equal((409, "metadata.import_running"), (second.Status, second.Code));
        Assert.Equal((409, "metadata.import_busy"), (preview.Status, preview.Code));
        Assert.Equal(["created", "created"], (await first).Outcomes);

        // Both are given back: the next file goes through.
        Assert.Equal(["skipped", "skipped"], (await ImportTestHost.ImportAsync(browser, "product", TwoProducts, apply: true)).Outcomes);
    }

    [Fact]
    public async Task A_check_that_breaks_does_not_answer_as_if_it_had_saved()
    {
        var browser = await host.CompanyAsync();
        host.BeforeFind = () => throw new InvalidOperationException("broken");

        var stopped = await ImportTestHost.ImportAsync(browser, "customer", ThreeCustomers, apply: false);

        Assert.Equal((500, "metadata.import_stopped"), (stopped.Status, stopped.Code));
        Assert.True(stopped["counts"].TryGetProperty("new", out _));
        Assert.False(stopped["counts"].TryGetProperty("created", out _));
    }

    /// <summary>What the exception says holds the row's name, as a database's or a parser's message can; the log must not.</summary>
    [Fact]
    public async Task An_import_that_breaks_says_how_far_it_got_and_logs_no_value()
    {
        var browser = await host.CompanyAsync();
        const string Secret = "Gizli Müştəri";
        host.BeforeCreate = data => data["name"]!.GetValue<string>() == Secret
            ? throw new InvalidOperationException($"duplicate key ({Secret})")
            : Task.CompletedTask;
        var file = $"Ad\nVeli\n{Secret}\nAli\n";
        host.Logs.Lines.Clear();

        var stopped = await ImportTestHost.ImportAsync(browser, "customer", file, apply: true);

        Assert.Equal((500, "metadata.import_stopped"), (stopped.Status, stopped.Code));
        Assert.Equal(3, stopped["row"].GetInt32());
        Assert.Equal(1, stopped["counts"].GetProperty("created").GetInt32());
        Assert.DoesNotContain(Secret, stopped.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Logs.Lines, line => line.Text.Contains(Secret, StringComparison.Ordinal));
        var line = Assert.Single(host.Logs.Lines, line => line.Category.EndsWith("RecordImportService", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Contains(nameof(InvalidOperationException), line.Message, StringComparison.Ordinal);

        host.BeforeCreate = null;
        Assert.Equal(["skipped", "created", "created"], (await ImportTestHost.ImportAsync(browser, "customer", file, apply: true)).Outcomes);
    }

    [Fact]
    public async Task A_refused_row_and_an_unreadable_file_leave_no_value_in_the_log()
    {
        var browser = await host.CompanyAsync();
        host.Logs.Lines.Clear();

        Assert.Equal(["invalid"], (await ImportTestHost.ImportAsync(browser, "customer", "Ad,VÖEN\nGizli Ad,GIZLI99\n", apply: false)).Outcomes);
        var unreadable = await ImportTestHost.ImportAsync(browser, "customer", "Ad\n\"Gizli Ad", apply: false);

        Assert.Equal((400, "metadata.import_file_unreadable"), (unreadable.Status, unreadable.Code));
        Assert.DoesNotContain("Exception", unreadable.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Logs.Lines, line => line.Text.Contains("gizli", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(host.Logs.Lines, line => line.Message.Contains(nameof(FormatException), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_a_default_vat_rate_an_empty_cell_is_refused_and_a_written_rate_is_not()
    {
        var browser = await host.CompanyAsync(withDefaultVatRate: false);
        var off = await BffHarness.PutJsonAsync(browser, "/api/catalog/vat-rates/18", new { isEnabled = false, isDefault = false });
        Assert.True(off.IsSuccessStatusCode, await off.Content.ReadAsStringAsync(Ct));

        var preview = await ImportTestHost.ImportAsync(
            browser, "product", "Kod,Ad,vatRate\nA-1,Kabel,\nA-2,Kabel,zw\nA-3,Kabel,18\nA-4,Kabel,99\n", apply: false);

        Assert.Equal(["invalid", "new", "invalid", "invalid"], preview.Outcomes);
        Assert.Equal(["vatRate:catalog.vat_rate_no_default"], preview.Errors(0));
        Assert.Equal(["vatRate:catalog.vat_rate_disabled"], preview.Errors(2));
        Assert.Equal(["vatRate:catalog.vat_rate_invalid"], preview.Errors(3));
        // Rule 174 (ERPCO-1040): the refusal says what the file holds, a rate that is switched off included.
        Assert.Equal(("18", "99"), (Typed(2), Typed(3)));

        string? Typed(int row) => preview["rows"][row].GetProperty("errors")[0].GetProperty("typed").GetString();
    }

    [Fact]
    public async Task Wrong_headers_are_named_and_a_value_without_a_header_is_refused()
    {
        var browser = await host.CompanyAsync();

        var wrong = await ImportTestHost.ImportAsync(browser, "customer", "Ad,Qiymət,Kredit limiti\nAlfa,1,2\n", apply: false);
        var nameless = await ImportTestHost.ImportAsync(browser, "customer", "Ad,\nAlfa,1\n", apply: false);

        Assert.Equal((400, "metadata.import_header_invalid"), (wrong.Status, wrong.Code));
        Assert.Equal(
            ["2:unknown", "3:unsupported"],
            wrong["columns"].EnumerateArray().Select(column => $"{column.GetProperty("column").GetInt32()}:{column.GetProperty("problem").GetString()}"));
        Assert.Equal([":metadata.import_cell_without_header"], nameless.Errors(0));
    }

    [Fact]
    public async Task A_code_typed_as_a_number_and_a_formula_are_refused()
    {
        var browser = await host.CompanyAsync();
        var file = ImportTestHost.Xlsx(sheet =>
        {
            sheet.Cell(1, 1).Value = "Kod";
            sheet.Cell(1, 2).Value = "Ad";
            sheet.Cell(2, 1).Value = 7;
            sheet.Cell(2, 2).Value = "Kabel";
            sheet.Cell(3, 1).Value = "007";
            sheet.Cell(3, 2).FormulaA1 = "\"Ka\"&\"bel\"";
            sheet.Cell(4, 1).Value = "008";
            sheet.Cell(4, 2).Value = "Lampa";
        });

        var preview = await ImportTestHost.ImportAsync(browser, "product", new ByteArrayContent(file), ImportFormats.XlsxContentType, apply: false);

        Assert.Equal(["invalid", "invalid", "new"], preview.Outcomes);
        Assert.Contains("code:metadata.import_cell_not_text", preview.Errors(0));
        Assert.Contains("name:metadata.import_cell_formula", preview.Errors(1));
        Assert.Equal("008", preview.Rows[2].GetProperty("key").GetString());
    }

    /// <summary>
    /// "1.250" is 1250 to one writer and 1.25 to another, so money written so is not guessed (decision 217). A field the company added:
    /// a customer file carries no other money, the credit limit is not loaded from a file.
    /// </summary>
    [Fact]
    public async Task A_company_money_field_that_can_be_read_two_ways_is_refused_with_what_to_write_and_nothing_is_saved()
    {
        var browser = await host.CompanyAsync();
        var deposit = new { name = "x_deposit", type = "money", precision = 2, label = new { en = "Deposit" } };
        var added = await BffHarness.PostJsonAsync(
            browser,
            "/api/metadata/entities/customer/overlay",
            new { baseVersion = 0, patch = new object[] { new { op = "add", path = "/customFields/-", value = deposit } } });
        Assert.True(added.StatusCode == HttpStatusCode.Created, await added.Content.ReadAsStringAsync(Ct));
        const string File = "name,x_deposit\nAlfa,1.250\nBeta,\"1,250\"\nQamma,\"1250,40\"\n";

        var preview = await ImportTestHost.ImportAsync(browser, "customer", File, apply: false);
        var applied = await ImportTestHost.ImportAsync(browser, "customer", File, apply: true);

        Assert.True(preview.Status == 200, preview.Body);
        Assert.Equal(["invalid", "invalid", "new"], preview.Outcomes);
        Assert.Equal(["x_deposit:metadata.import_amount_mark"], preview.Errors(0));
        Assert.Equal(["x_deposit:metadata.import_amount_mark"], preview.Errors(1));
        var refused = preview.Rows[1].GetProperty("errors")[0];
        Assert.Equal("1,250", refused.GetProperty("typed").GetString());
        Assert.Equal(["1250", "1.25"], refused.GetProperty("meant").EnumerateArray().Select(meant => meant.GetString()));
        Assert.Equal((422, "metadata.import_rows_invalid"), (applied.Status, applied.Code));
        Assert.Empty(await ImportTestHost.NamesAsync(browser, "customer"));
    }

    /// <summary>With no declared length the size is known only by reading: the body must be counted, or a file of any size is read.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_body_over_the_cap_is_refused_with_or_without_a_declared_size(bool chunked)
    {
        var browser = await host.CompanyAsync();
        var bytes = Encoding.UTF8.GetBytes("Ad\n" + new string('\n', 2 * 1024 * 1024));
        HttpContent content = chunked ? new UndeclaredContent(bytes) : new ByteArrayContent(bytes);

        var refused = await ImportTestHost.ImportAsync(browser, "customer", content, ImportFormats.CsvContentType, apply: false);

        Assert.Equal((400, "metadata.limit_exceeded"), (refused.Status, refused.Code));
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/octet-stream")]
    public async Task Another_content_type_is_refused(string contentType)
    {
        var browser = await host.CompanyAsync();

        var refused = await ImportTestHost.ImportAsync(browser, "customer", new ByteArrayContent([1]), contentType, apply: false);

        Assert.Equal((415, "metadata.import_type_unsupported"), (refused.Status, refused.Code));
    }

    [Theory]
    [InlineData("invoice")]
    [InlineData("x_contract")]
    public async Task Any_other_entity_is_not_found(string entity)
    {
        var browser = await host.CompanyAsync();

        Assert.Equal(404, (await ImportTestHost.ImportAsync(browser, entity, "Ad\nA\n", apply: false)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/api/metadata/records/{entity}/import/template", Ct)).StatusCode);
    }

    /// <summary>
    /// The workbook a company fills in is built from its own definition, reads back under the same names, and says what is needed: the VAT
    /// rate is, as long as the company has no default to fill in.
    /// </summary>
    [Theory]
    [InlineData("az", "Məhsul", "İzah", "Kod", "bəli", "xeyr")]
    [InlineData("en", "Product", "Explanation", "Code", "yes", "no")]
    [InlineData("xx", "Product", "Explanation", "Code", "yes", "no")]
    public async Task The_template_has_the_companys_columns_and_comes_back_filled(
        string language, string sheetName, string notesName, string codeHeader, string yes, string no)
    {
        var browser = await host.CompanyAsync(withDefaultVatRate: false);
        var overlay = await BffHarness.PostJsonAsync(browser, "/api/metadata/entities/product/overlay", new
        {
            baseVersion = 0,
            patch = new[]
            {
                new { op = "add", path = "/customFields/-", value = new { name = "x_ref", type = "string", label = new { en = "Shelf", az = "Rəf" } } },
            },
        });
        Assert.True(overlay.IsSuccessStatusCode, await overlay.Content.ReadAsStringAsync(Ct));

        using (var without = await TemplateAsync(browser, "product", language))
        {
            Assert.Equal(yes, VatRequired(without));
        }

        var saved = await BffHarness.PutJsonAsync(browser, "/api/catalog/vat-rates/18", new { isEnabled = true, isDefault = true });
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync(Ct));
        using var workbook = await TemplateAsync(browser, "product", language);
        var sheet = workbook.Worksheet(1);
        Assert.Equal([sheetName, notesName], workbook.Worksheets.Select(worksheet => worksheet.Name));
        string[] headers = [.. sheet.Row(1).CellsUsed().Select(cell => cell.GetString())];
        Assert.Equal(9, headers.Length);
        Assert.Equal(codeHeader, headers[0]);
        Assert.Equal(language == "az" ? "Qrup" : "Group", headers[2]);
        Assert.Equal(language == "az" ? "Rəf" : "Shelf", headers[^2]);
        Assert.Equal(language == "az" ? "Seriya üzrə uçot" : "Kept by series", headers[^1]);
        Assert.Equal(no, VatRequired(workbook));

        // The headers are filled in by position, so each one must still mean its field.
        string[] fields = ["code", "article", "group", "name", "kind", "unit", "vatRate", "x_ref"];
        string[] values = ["007", "ART", "Kabellər / Mis", "Kabel", "goods", "MTR", "0", "R-4"];
        for (var column = 0; column < values.Length; column++)
        {
            sheet.Cell(2, column + 1).Value = values[column];
        }

        using var filled = new MemoryStream();
        workbook.SaveAs(filled);
        var applied = await ImportTestHost.ImportAsync(
            browser, "product", new ByteArrayContent(filled.ToArray()), ImportFormats.XlsxContentType, apply: true);

        Assert.True(applied.Status == 200, applied.Body);
        var data = Assert.Single(await ImportTestHost.RecordsAsync(browser, "product")).GetProperty("data");
        // The record holds the folder's id where the file held its path.
        Assert.Equal(values.Where((_, column) => column != 2), fields.Where(field => field != "group").Select(field => data.GetProperty(field).GetString()));
        Assert.Equal(["Kabellər:0", "Kabellər / Mis:1"], await GroupsAsync(browser));

        static string VatRequired(XLWorkbook template)
        {
            var header = template.Worksheet(1).Cell(1, 7).GetString();
            return template.Worksheet(2).RowsUsed().First(row => row.Cell(1).GetString() == header).Cell(2).GetString();
        }
    }

    /// <summary>The examples the template shows are rows the import takes.</summary>
    [Theory]
    [InlineData("product")]
    [InlineData("customer")]
    [InlineData("supplier")]
    public async Task The_templates_examples_can_be_loaded(string entity)
    {
        var browser = await host.CompanyAsync();
        using var workbook = await TemplateAsync(browser, entity, "az");
        var notes = workbook.Worksheet(2);
        var first = notes.RowsUsed().Single(row => row.Cell(1).GetString() == "Nümunələr").RowNumber() + 1;
        var file = ImportTestHost.Xlsx(sheet =>
        {
            for (var row = 0; row < 3; row++)
            {
                for (var column = 1; column <= 3; column++)
                {
                    sheet.Cell(row + 1, column).Value = notes.Cell(first + row, column).GetString();
                }
            }
        });

        var preview = await ImportTestHost.ImportAsync(browser, entity, new ByteArrayContent(file), ImportFormats.XlsxContentType, apply: false);

        Assert.True(preview.Status == 200, preview.Body);
        Assert.Equal(["new", "new"], preview.Outcomes);
    }

    private static async Task<XLWorkbook> TemplateAsync(HttpClient browser, string entity, string language)
    {
        var response = await browser.GetAsync($"/api/metadata/records/{entity}/import/template?language={language}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ImportFormats.XlsxContentType, response.Content.Headers.ContentType?.MediaType);
        return new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct)));
    }

    private static async Task CreateAsync(HttpClient browser, string entity, object data)
    {
        var created = await BffHarness.PostJsonAsync(browser, $"/api/metadata/records/{entity}", new { data });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>A body that does not say how long it is, so it goes out in chunks.</summary>
    private sealed class UndeclaredContent(byte[] content) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(content).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
