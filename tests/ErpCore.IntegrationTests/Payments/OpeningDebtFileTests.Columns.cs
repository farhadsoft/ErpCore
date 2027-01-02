using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.DebtFileCalls;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>The list of another program (ERPCO-997): a person says which column is which, and its title and total row are not read as debts.</summary>
public sealed partial class OpeningDebtFileTests
{
    private const string HeaderInvalid = "metadata.import_header_invalid";

    [Theory]
    [InlineData(Customers, "Müştəri", "customer", "Saldo")]
    [InlineData(Suppliers, "Təchizatçı", "supplier", "Сальдо")]
    public async Task A_balance_is_loaded_only_once_a_person_says_it_is_the_debt(string side, string header, string party, string balance)
    {
        await using var company = await CompanyAsync("file-columns");
        await company.CreateCustomerAsync("Sahil MMC", TaxId(1));
        await SupplierAsync(company, "Sahil MMC", TaxId(2));
        var file = $"Siyahı,,,\n,,,\n{header},Son satış,{balance},Qeyd\nSahil MMC,dünən,250.40,x\nCəmi,,250.40,\n";
        var columns = $"columns=1:{party},2:-,3:amount,4:-";

        var refused = await HeaderRefusedAsync(company.Client, side, file);
        Assert.Equal(["unknown", "balance", "unknown", "missing"], Said(refused, "problem"));

        var look = await LookAsync(company.Client, side, file, columns);
        Assert.Equal([party, null, "amount", null], Said(look, "field"));
        look = await LookAsync(company.Client, side, file);
        Assert.Equal([party, null, null, null], Said(look, "field"));
        Assert.Equal([null, "unknown", "balance", "unknown"], Said(look, "problem"));
        Assert.Equal((1, 3), (look.GetProperty("rows").GetInt32(), look.GetProperty("headerRow").GetInt32()));
        Assert.Equal(["5 Cəmi"], LeftOut(look));

        // A look saves nothing, so the columns are still asked about.
        await HeaderRefusedAsync(company.Client, side, file);

        var check = await SentAsync(company.Client, side + $"/import?{columns}", file);
        Assert.StartsWith("rows=1 toSave=1 empty=0 invalid=0", Counts(check), StringComparison.Ordinal);
        Assert.Equal((4, "250.40"), (Rows(check).Single().GetProperty("row").GetInt32(), Field(Rows(check).Single(), "amount")));
        Assert.Equal(3, check.GetProperty("headerRow").GetInt32());
        Assert.Equal(["5 Cəmi"], LeftOut(check));
        Assert.False(check.GetProperty("remembered").GetBoolean());

        // The total row is read when the person says that it is a debt.
        var kept = await SentAsync(company.Client, side + $"/import?{columns}&keepTotals=true", file);
        Assert.Equal($"payments.{party}_not_found", Field(Assert.Single(ErrorsOf(kept, 5)), "code"));
        Assert.Empty(LeftOut(kept));

        await company.TrackedAsync(async () => await OkAsync(await SendAsync(
            company.Client, side + $"/import/apply?{columns}", Encoding.UTF8.GetBytes(file), key: Guid.NewGuid().ToString("N"))));
        var saved = (await ReadAsync(company, side)).GetProperty("rows").EnumerateArray();
        Assert.Equal("250.40", Field(Assert.Single(saved), "amount"));
    }

    [Fact]
    public async Task What_was_chosen_is_kept_for_the_next_file_of_the_same_kind_only()
    {
        await using var company = await CompanyAsync("file-remember");
        await company.CreateCustomerAsync("Sahil MMC", TaxId(1));
        const string File = "Ad,Saldo,Qeyd\nSahil MMC,10,x\n";
        await SentAsync(company.Client, Customers + "/import?columns=2:amount,3:-", File);

        var next = await company.CheckedAsync(Customers, "Qeyd,Ad,Saldo\ny,Sahil MMC,20\n");

        Assert.Equal("20.00", Field(Rows(next).Single(), "amount"));
        Assert.True(next.GetProperty("remembered").GetBoolean());

        // What customers owe says nothing of what suppliers are owed.
        await HeaderRefusedAsync(company.Client, Suppliers, File);
    }

    [Fact]
    public async Task A_suppliers_documents_have_no_field_and_their_columns_may_be_left_out()
    {
        await using var company = await CompanyAsync("file-documents");
        await SupplierAsync(company, "Alfa MMC", TaxId(1));
        var file = $"Təchizatçı,Borc,Nömrə,Tarix\nAlfa MMC,10,Q-1,{Old}\n";

        var look = await LookAsync(company.Client, Suppliers, file);
        Assert.Equal([null, null, "not_kept", "not_kept"], Said(look, "problem"));
        Assert.Equal(["supplier", "amount", null, null], Said(look, "field"));
        Assert.Equal(["supplier", "taxId", "amount"], look.GetProperty("fields").EnumerateArray().Select(field => Field(field, "name")));

        var left = await SentAsync(company.Client, Suppliers + "/import?columns=1:supplier,2:amount,3:-,4:-", file);
        Assert.False(left.GetProperty("documentsNotKept").GetBoolean());

        // They are never kept, so there is nothing to remember about them, and the next check says so again.
        var next = await company.CheckedAsync(Suppliers, file);
        Assert.False(next.GetProperty("remembered").GetBoolean());
        Assert.True(next.GetProperty("documentsNotKept").GetBoolean());
    }

    [Fact]
    public async Task A_total_row_is_found_where_only_tax_ids_name_the_customers()
    {
        await using var company = await CompanyAsync("file-tax-total");
        await company.CreateCustomerAsync("Sahil MMC", TaxId(1));

        await company.CreateCustomerAsync("Alfa MMC", TaxId(2));

        // In the middle of the file: a last row would be a total by its place alone.
        var check = await company.CheckedAsync(Customers, $"VÖEN,Nömrə,Məbləğ\n{TaxId(1)},,10\n,Yekun,10\n{TaxId(2)},,5\n");

        Assert.StartsWith("rows=2 toSave=2 empty=0 invalid=0", Counts(check), StringComparison.Ordinal);
        Assert.Equal(["3 Yekun"], LeftOut(check));
    }

    [Theory]
    [InlineData(Customers, "columns=0:customer")]
    [InlineData(Suppliers, "columns=1")]
    [InlineData(Customers, "headerRow=11")]
    public async Task A_choice_that_says_nothing_is_refused(string side, string choice)
    {
        await using var company = await CompanyAsync("file-choice");
        var file = "Ad,Borc,Nömrə\nSahil MMC,10,A-1\n"u8.ToArray();

        foreach (var path in (string[])["/import", "/import/columns", "/import/apply"])
        {
            await RefusedAsync(
                SendAsync(company.Client, $"{side}{path}?{choice}", file, key: Guid.NewGuid().ToString("N")),
                HttpStatusCode.BadRequest, "metadata.import_choice_invalid");
        }
    }

    [Theory]
    [InlineData(Customers, "columns=3:nonsense")]
    [InlineData(Suppliers, "columns=3:number")]
    public async Task A_field_the_file_does_not_have_is_refused_with_its_column(string side, string choice)
    {
        await using var company = await CompanyAsync("file-field");
        var file = "Ad,Borc,Nömrə\nSahil MMC,10,A-1\n"u8.ToArray();

        foreach (var path in (string[])["/import", "/import/apply"])
        {
            await RefusedAsync(
                SendAsync(company.Client, $"{side}{path}?{choice}", file, key: Guid.NewGuid().ToString("N")),
                HttpStatusCode.BadRequest, HeaderInvalid);
        }
    }

    /// <summary>Other programs shorten the heading of the document's number (decision 226).</summary>
    [Theory]
    [InlineData(Customers, "Müştəri", "Sənəd №")]
    [InlineData(Customers, "Müştəri", "Qaimə №")]
    [InlineData(Suppliers, "Təchizatçı", "Sənəd №")]
    [InlineData(Suppliers, "Təchizatçı", "Qaimə №")]
    public async Task A_short_heading_of_the_number_is_known(string side, string party, string heading)
    {
        await using var company = await CompanyAsync("file-short-number");
        await PartyOfAsync(company, side, "Good MMC", TaxId(1));

        // A supplier's file does not keep the number: a heading it knows is "not_kept", any other "unknown".
        var look = await LookAsync(company.Client, side, $"{party},Məbləğ,{heading},Tarix\nGood MMC,5,Q-17,{Old}\n");

        var column = look.GetProperty("columns")[2];
        Assert.Equal(side == Customers ? ("number", null) : (null, "not_kept"), (Field(column, "field"), Field(column, "problem")));
    }

    /// <summary>Only the customers' file: a supplier's does not keep numbers.</summary>
    [Fact]
    public async Task A_row_with_a_date_names_the_column_that_may_hold_its_number()
    {
        await using var company = await CompanyAsync("file-number-left");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));

        var check = await SentAsync(
            company.Client,
            Customers + "/import?columns=" + Uri.EscapeDataString("3:-"),
            $"customer,amount,Kağız,documentDate\nGood MMC,5,Q-17,{Old}\nGood MMC,6,,{Old}\n");

        var named = Assert.Single(ErrorsOf(check, 2));
        Assert.Equal("payments.opening_row_number_missing", Field(named, "code"));
        Assert.Equal(["Kağız"], Texts(named, "notLoaded"));
        Assert.Contains("\"Kağız\"", Field(named, "message"), StringComparison.Ordinal);

        // The column holds nothing in this row, so it is not what the row lacks.
        Assert.False(Assert.Single(ErrorsOf(check, 3)).TryGetProperty("notLoaded", out _));
    }

    [Theory]
    [InlineData(Customers)]
    [InlineData(Suppliers)]
    public async Task A_row_without_a_tax_id_names_the_column_that_may_hold_its_name(string side)
    {
        await using var company = await CompanyAsync("file-name-left");
        await PartyOfAsync(company, side, "Good MMC", TaxId(1));

        var check = await SentAsync(
            company.Client,
            side + "/import?columns=" + Uri.EscapeDataString("1:-"),
            $"Firma,taxId,amount\nGood MMC,{TaxId(1)},5\nGood MMC,,6\n,,7\nGood MMC,{TaxId(2)},8\n");

        Assert.Empty(ErrorsOf(check, 2));
        var named = Assert.Single(ErrorsOf(check, 3));
        Assert.Equal("payments.opening_row_party_missing", Field(named, "code"));
        Assert.Equal(["Firma"], Texts(named, "notLoaded"));
        Assert.False(Assert.Single(ErrorsOf(check, 4)).TryGetProperty("notLoaded", out _));

        // What nobody has is the tax ID, and nothing calls it a name.
        var unknown = Assert.Single(ErrorsOf(check, 5));
        Assert.Equal(("taxId", TaxId(2)), (Field(unknown, "field"), Field(unknown, "typed")));
        Assert.False(unknown.TryGetProperty("sameName", out _));
    }

    private static Task<Guid> PartyOfAsync(SalesHarness company, string side, string name, string taxId) =>
        side == Customers ? company.CreateCustomerAsync(name, taxId) : SupplierAsync(company, name, taxId);

    private static string?[] Texts(JsonElement error, string name) => [.. error.GetProperty(name).EnumerateArray().Select(each => each.GetString())];

    private static async Task<JsonElement> HeaderRefusedAsync(HttpClient browser, string side, string file)
    {
        using var response = await CheckAsync(browser, side, file);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal((HttpStatusCode.BadRequest, HeaderInvalid), (response.StatusCode, Field(body, "code")));
        return body;
    }

    private static Task<JsonElement> LookAsync(HttpClient browser, string side, string file, string choice = "") =>
        SentAsync(browser, side + $"/import/columns?language=az&{choice}", file);

    private static async Task<JsonElement> SentAsync(HttpClient browser, string path, string file) =>
        await OkAsync(await SendAsync(browser, path, Encoding.UTF8.GetBytes(file)));

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        }
    }

    private static string?[] Said(JsonElement answer, string name) =>
        [.. answer.GetProperty("columns").EnumerateArray().Select(column => Field(column, name))];

    private static string[] LeftOut(JsonElement answer) =>
        [.. answer.GetProperty("totals").EnumerateArray().Select(total => $"{total.GetProperty("row")} {Field(total, "word")}")];
}
