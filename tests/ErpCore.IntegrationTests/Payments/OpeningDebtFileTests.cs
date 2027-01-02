using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.Infrastructure.Import;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Payments.DebtFileCalls;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// Old debts loaded from a file (ERPCO-958, decision 211): of customers, as one total or by document, and to suppliers, added up. The
/// file is checked without a write and saved whole or not at all; no debt is written twice.
/// </summary>
public sealed partial class OpeningDebtFileTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string Total = "Köhnə borc";

    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static readonly DateOnly Start = Today.AddDays(-9);

    private static readonly string Before = Text(Start.AddDays(-1));

    private static readonly string Old = Text(Start.AddDays(-30));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_file_of_another_program_is_loaded_as_totals_and_documents_and_booked()
    {
        await using var company = await CompanyAsync("file-books");
        await company.CreateCustomerAsync("Sahil Kafe MMC", TaxId(1));
        await company.CreateCustomerAsync("Nur Market", TaxId(2));
        await company.CreateCustomerAsync("İnci Şirniyyat", TaxId(3));
        var due = Text(Start.AddDays(5));
        var file = "Alıcı,VÖEN,Qalıq borc,Sənədin nömrəsi,Tarix,Ödəniş müddəti\n"
            + $"Another name,{TaxId(1)},\"250,40\",,,\n"
            + $"nur market,,30,A-1,{Old},{due}\n"
            + $"Nur Market,,20.5,A-2,{Start.AddDays(-3):dd.MM.yyyy},\n"
            + $"İNCİ ŞİRNİYYAT,,9.10,A-1,{Old},\n"
            + "Nobody,,0,,,\n"
            + "Nobody else,,,,,\n";

        var check = await company.CheckedAsync(Customers, file);

        Assert.Equal("rows=6 toSave=4 empty=2 invalid=0 filled=1 parties=3 amount=310.00", Counts(check));
        Assert.Equal(
            (Text(Start), "AZN", Total, Before),
            (Field(check, "entryDate"), Field(check, "currency"), Field(check, "totalNumber"), Field(check, "totalDate")));
        Assert.Equal(
            [
                $"2 new Sahil Kafe MMC {Total} {Before}  250.40 True",
                $"3 new Nur Market A-1 {Old} {due} 30.00 False",
                $"4 new Nur Market A-2 {Text(Start.AddDays(-3))}  20.50 False",
                $"5 new İnci Şirniyyat A-1 {Old}  9.10 False",
                "6 empty     0.00 False",
                "7 empty     0.00 False",
            ],
            Rows(check).Select(row =>
                $"{row.GetProperty("row")} {Field(row, "outcome")} {Field(row, "customerName")} {Field(row, "number")} {Field(row, "documentDate")} {Field(row, "dueDate")} {Field(row, "amount")} {row.GetProperty("filled").GetBoolean()}"));
        Assert.Empty(await SavedAsync(company));

        var load = await company.LoadedAsync(Customers, file);

        Assert.Equal(Counts(check), Counts(load));
        Assert.Equal(
            [
                $"İnci Şirniyyat A-1 {Old}  9.10 posted", $"Nur Market A-1 {Old} {due} 30.00 posted",
                $"Nur Market A-2 {Text(Start.AddDays(-3))}  20.50 posted", $"Sahil Kafe MMC {Total} {Before}  250.40 posted",
            ],
            await SavedAsync(company));

        // The journal holds the sum of the file, and the receivables report agrees with it.
        var report = await ReadAsync(company, $"/api/reporting/receivables?asOf={Text(Start)}");
        var books = report.GetProperty("reconciliation");
        Assert.Equal(
            ("310.00", "310.00", "0.00"), (Field(books, "subLedger"), Field(books, "ledger"), Field(books, "difference")));
    }

    [Fact]
    public async Task No_debt_is_written_twice_by_a_second_file()
    {
        await using var company = await CompanyAsync("file-again");
        await company.CreateCustomerAsync("Whole MMC", TaxId(1));
        await company.CreateCustomerAsync("Papers MMC", TaxId(2));
        var file = $"customer,amount,number,documentDate\nWhole MMC,100,,\nPapers MMC,40,A-1,{Old}\nPapers MMC,2.50,A-2,{Old}\n";
        await company.LoadedAsync(Customers, file);

        const string Duplicate = "payments.opening_debt_duplicate";
        var again = await company.RowsRefusedAsync(Customers, file, $"2|{Duplicate}", $"3|{Duplicate}", $"4|{Duplicate}");

        var first = Assert.Single(ErrorsOf(again, 2));
        Assert.Equal(("100.00", "number"), (Field(first, "standing"), Field(first, "field")));
        Assert.Contains($"Whole MMC already has the old debt {Total}", Field(first, "message"), StringComparison.Ordinal);

        // The headers of another language, the total typed in another case or as Ukraine calls it: still the same debts.
        await company.RowsRefusedAsync(
            Customers,
            $"Klient,Kwota,Numer,Data\nWhole MMC,100,,\nWhole MMC,100,KÖHNƏ BORC,{Old}\nPapers MMC,40,a-1,{Old}\n",
            $"2|{Duplicate}", $"3|{Duplicate}", $"4|{Duplicate}");
        await company.RowsRefusedAsync(
            Customers, $"customer,amount,number,documentDate\nWhole MMC,100,Старий борг,{Old}\n", "2|payments.opening_debt_total_refused");

        // A total beside documents and a document beside a total would count the customer twice.
        var mixed = await company.RowsRefusedAsync(
            Customers,
            $"customer,amount,number,documentDate\nPapers MMC,42.50,,\nWhole MMC,1,A-9,{Old}\n",
            "2|payments.opening_debt_total_refused", "3|payments.opening_debt_total_exists");
        Assert.Equal("42.50", Field(Assert.Single(ErrorsOf(mixed, 2)), "standing"));
        Assert.Equal("100.00", Field(Assert.Single(ErrorsOf(mixed, 3)), "standing"));
        Assert.Equal(3, (await SavedAsync(company)).Count);

        // A debt taken back leaves room for the right one.
        var total = (await ReadAsync(company, Customers)).GetProperty("rows").EnumerateArray().Single(row => Field(row, "customerName") == "Whole MMC");
        await company.TrackedAsync(() => CreatedAsync(
            CustomerOpeningDebtTests.ReverseAsync(company.Client, total.GetProperty("id").GetGuid())));
        await company.LoadedAsync(Customers, $"customer,amount,number,documentDate\nWhole MMC,1,A-9,{Old}\n");
    }

    [Fact]
    public async Task Every_wrong_row_is_named_with_what_is_wrong_and_nothing_is_saved()
    {
        await using var company = await CompanyAsync("file-rows");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));
        await company.CreateCustomerAsync("Sahil Kafe MMC", TaxId(2));
        await company.CreateCustomerAsync("Two Shops", TaxId(3));
        await company.CreateCustomerAsync("TWO SHOPS", TaxId(4));
        var gone = await company.CreateCustomerAsync("Gone MMC", TaxId(5));
        await OwnerAsync($"UPDATE parties.parties SET is_active = false WHERE id = '{gone}'");
        await SupplierAsync(company, "Supply MMC", TaxId(6));
        var shop = await company.CreateWarehouseAsync();
        using var switched = await company.PutJsonAsync($"/api/parties/retail-buyers/{shop}", new { offered = true });
        var buyer = Field(await switched.Content.ReadFromJsonAsync<JsonElement>(Ct), "name");
        string[] rows =
        [
            // As other programs write a date.
            $"Good MMC,,1,OK-1,{Start.AddDays(-30):dd.MM.yyyy} 0:00:00,",
            $"Good MMC,,1,,{Old},",
            "Good MMC,,1,A-3,,",
            $"Good MMC,,1,A-4,{Text(Start)},",
            "Good MMC,,1,A-5,1999-12-31,",
            "Good MMC,,1,A-6,03/04/2025,",
            $"Good MMC,,1,A-7,{Old},{Text(Start.AddDays(-31))}",
            $"Good MMC,,-5,A-8,{Old},",
            $"Good MMC,,1.0005,A-9,{Old},",
            $"Good MMC,,many,A-10,{Old},",
            $"Good MMC,,1,{new string('7', 65)},{Old},",
            "Sahil Kafe,,1,,,",
            $"Good MMC,{TaxId(6)},1,,,",
            "Two Shops,,1,,,",
            "Gone MMC,,1,,,",
            // Its name has a comma of its own.
            $"\"{buyer}\",,1,,,",
            ",,1,,,",
            $"Sahil Kafe MMC,,1,B-1,{Old},",
            $"Sahil Kafe MMC,,2,b-1,{Old},",
            "Sahil Kafe MMC,,3,,,",
            $"Two Shops,{TaxId(3)},1,,,{Text(Start.AddDays(-20))}",
            "Two Shop,,1,,,",
        ];

        var check = await company.RowsRefusedAsync(
            Customers,
            "customer,taxId,amount,number,documentDate,dueDate\n" + string.Join('\n', rows) + "\n",
            "3|payments.opening_row_number_missing",
            "4|payments.opening_row_date_missing",
            "5|payments.opening_debt_date_invalid",
            "6|payments.opening_debt_date_invalid",
            "7|payments.opening_row_date",
            "8|payments.opening_debt_due_date_invalid",
            "9|payments.opening_row_negative",
            "10|payments.amount_invalid",
            "11|payments.opening_row_amount",
            "12|payments.opening_debt_number_invalid",
            "13|payments.customer_not_found",
            "14|payments.customer_not_found",
            "15|payments.opening_row_party_ambiguous",
            "16|payments.customer_not_allowed",
            "17|payments.retail_buyer_no_debt",
            "18|payments.opening_row_party_missing",
            "19|payments.opening_debt_duplicate",
            "20|payments.opening_debt_duplicate",
            "21|payments.opening_debt_total_mixed",
            "22|payments.opening_debt_due_date_invalid",
            "23|payments.customer_not_found");

        Assert.Equal("rows=22 toSave=1 empty=0 invalid=21 filled=0 parties=1 amount=1.00", Counts(check));

        // The nearest name is a hint: the row stays without a customer.
        var close = Rows(check).Single(row => row.GetProperty("row").GetInt32() == 13);
        Assert.Equal(("Sahil Kafe MMC", null), (Field(Assert.Single(ErrorsOf(check, 13)), "nearest"), Field(close, "customerId")));
        Assert.Contains("Load the customers first", Field(ErrorsOf(check, 13)[0], "message"), StringComparison.Ordinal);

        // Two names are as near as each other, so neither is offered.
        Assert.Null(Field(ErrorsOf(check, 23)[0], "nearest"));

        // A tax ID that is wrong is not passed over for a name that is right.
        Assert.Equal(("taxId", TaxId(6)), (Field(ErrorsOf(check, 14)[0], "field"), Field(ErrorsOf(check, 14)[0], "typed")));
        Assert.Equal([20], ErrorsOf(check, 19)[0].GetProperty("rows").EnumerateArray().Select(row => row.GetInt32()));
        foreach (var row in new[] { 5, 6 })
        {
            Assert.Contains($"from 2000-01-01 to {Before}", Field(ErrorsOf(check, row)[0], "message"), StringComparison.Ordinal);
        }

        Assert.Contains("like 250.40", Field(ErrorsOf(check, 11)[0], "message"), StringComparison.Ordinal);
        Assert.Contains("Empty the due date", Field(ErrorsOf(check, 22)[0], "message"), StringComparison.Ordinal);
        Assert.Empty(await SavedAsync(company));
    }

    /// <summary>A mistyped tax ID beside a right name shows whose name it is, with the tax ID that was meant (decision 226).</summary>
    [Theory]
    [InlineData(Customers, "customer")]
    [InlineData(Suppliers, "supplier")]
    public async Task A_wrong_tax_id_names_who_has_the_rows_name(string side, string party)
    {
        await using var company = await CompanyAsync("file-same-name");
        await PartyOfAsync(company, side, "Halva Sexi", TaxId(1));

        var check = await company.RowsRefusedAsync(
            side,
            $"{party},taxId,amount\nhalva sexi,{TaxId(2)},5\nHalva Sexy,{TaxId(3)},5\n",
            $"2|payments.{party}_not_found",
            $"3|payments.{party}_not_found");

        var error = Assert.Single(ErrorsOf(check, 2));
        var same = Assert.Single(error.GetProperty("sameName").EnumerateArray());
        Assert.Equal(("Halva Sexi", TaxId(1)), (Field(same, "name"), Field(same, "taxId")));
        Assert.Equal(("taxId", TaxId(2)), (Field(error, "field"), Field(error, "typed")));
        Assert.Contains($"Halva Sexi, tax ID {TaxId(1)}", Field(error, "message"), StringComparison.Ordinal);
        Assert.Null(Field(error, "nearest"));

        // Another name is only near, and is not called the same; the row's own name is said beside the tax ID (decision 174).
        var unknown = Assert.Single(ErrorsOf(check, 3));
        Assert.False(unknown.TryGetProperty("sameName", out _));
        Assert.Contains($"There is no {party} named Halva Sexy with the tax ID {TaxId(3)}.", Field(unknown, "message"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("parties.read", true)]
    public async Task The_tax_id_of_the_same_name_is_shown_only_to_who_may_read_cards(string right, bool shown)
    {
        await using var company = await CompanyAsync("file-same-reader");
        await company.CreateCustomerAsync("Halva Sexi", TaxId(1));
        var email = $"file-reader-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, ["Warehouse"])).StatusCode);
        await company.Handler.AcceptInvitationAsync(email);
        await LocationScopeSetup.GrantAsync(
            company.Handler, company.Client, email, ["payments.opening", .. right.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);
        var member = company.Handler.NewBrowser();
        await BffHarness.LoginAsync(member, email);

        var check = await SentAsync(member, Customers + "/import", $"customer,taxId,amount\nHalva Sexi,{TaxId(2)},5\n");

        var error = Assert.Single(ErrorsOf(check, 2));
        var same = Assert.Single(error.GetProperty("sameName").EnumerateArray());
        Assert.Equal(("Halva Sexi", shown ? TaxId(1) : null), (Field(same, "name"), Field(same, "taxId")));
        Assert.Equal(shown, Field(error, "message")!.Contains(TaxId(1), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("-")]
    [InlineData(" . ")]
    [InlineData("\u2013")]
    [InlineData("\u2014")]
    public async Task A_dash_for_a_tax_id_is_no_tax_id(string dash)
    {
        await using var company = await CompanyAsync("file-dash");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));
        await company.CreateCustomerAsync("Two Shops", TaxId(2));
        await company.CreateCustomerAsync("Two Shops", TaxId(3));

        var check = await company.RowsRefusedAsync(
            Customers,
            $"customer,taxId,amount\nGood MMC,{dash},5\nNobody,{dash},5\nTwo Shops,{dash},5\n,{dash},5\n",
            "3|payments.customer_not_found",
            "4|payments.opening_row_party_ambiguous",
            "5|payments.opening_row_party_missing");

        Assert.Equal(("customer", "Nobody"), (Field(ErrorsOf(check, 3)[0], "field"), Field(ErrorsOf(check, 3)[0], "typed")));
        Assert.Contains("named Nobody", Field(ErrorsOf(check, 3)[0], "message"), StringComparison.Ordinal);
        Assert.Equal("customer", Field(ErrorsOf(check, 4)[0], "field"));
        Assert.Contains("Write the tax ID of the one that is meant", Field(ErrorsOf(check, 4)[0], "message"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Customers, "customer")]
    [InlineData(Suppliers, "supplier")]
    public async Task A_tax_id_that_excel_made_a_number_finds_its_owner_without_the_zeros_too(string side, string party)
    {
        await using var company = await CompanyAsync("file-numbers");
        await PartyAsync("Whole MMC", TaxId(1), TaxId(1));
        await PartyAsync("Zeros MMC", TaxId(2), "0012345678");
        await PartyAsync("Text MMC", TaxId(3), "0087654321");
        await PartyAsync("Exact LLC", TaxId(4), "55501234");
        await PartyAsync("Padded MMC", TaxId(5), "0055501234");

        var check = await BookAsync(
            company,
            side,
            [party, "taxId", "amount"],
            ["", double.Parse(TaxId(1), CultureInfo.InvariantCulture), 5],
            ["", 12345678, 5],
            ["", "87654321", 5],
            ["", 55501234, 5],
            ["", 777, 5],
            ["", 1400057421.5, 5],
            ["", 1234567890123456d, 5]);

        Assert.Equal(
            [
                "2 Whole MMC ", "3 Zeros MMC ", $"4  payments.{party}_not_found", "5 Exact LLC ", $"6  payments.{party}_not_found",
                "7  metadata.import_cell_not_text", "8  metadata.import_cell_not_text",
            ],
            Rows(check).Select(row =>
                $"{row.GetProperty("row")} {Field(row, party + "Name")} {string.Join(',', row.GetProperty("errors").EnumerateArray().Select(error => Field(error, "code")))}"));
        Assert.Equal("777", Field(ErrorsOf(check, 6)[0], "typed"));

        async Task PartyAsync(string name, string taxId, string stored)
        {
            var id = side == Customers ? await company.CreateCustomerAsync(name, taxId) : await SupplierAsync(company, name, taxId);
            await OwnerAsync($"UPDATE parties.parties SET tax_id = '{stored}' WHERE id = '{id}'");
        }
    }

    [Fact]
    public async Task A_number_that_fits_two_tax_ids_with_zeros_chooses_neither()
    {
        await using var company = await CompanyAsync("file-two-lengths", "UA", "UAH");
        await BuyerAsync(1, "01234567");
        await BuyerAsync(2, "0001234567");

        var check = await BookAsync(company, Customers, ["taxId", "amount"], [1234567, 5]);

        var error = Assert.Single(ErrorsOf(check, 2));
        Assert.Equal("payments.opening_row_tax_id_two_ways", Field(error, "code"));
        Assert.Equal(["01234567", "0001234567"], error.GetProperty("meant").EnumerateArray().Select(taxId => taxId.GetString()));
        Assert.Contains("the tax ID 01234567 or 0001234567.", Field(error, "message"), StringComparison.Ordinal);

        async Task BuyerAsync(int seed, string taxId)
        {
            var id = await company.CreateCustomerAsync($"Buyer {taxId}", TaxId(seed));
            await OwnerAsync($"UPDATE parties.parties SET tax_id = '{taxId}' WHERE id = '{id}'");
        }
    }

    [Fact]
    public async Task A_document_number_that_excel_made_a_number_is_taken_as_its_digits()
    {
        await using var company = await CompanyAsync("file-document-numbers");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));

        var check = await BookAsync(
            company, Customers, ["customer", "amount", "number", "documentDate"], ["Good MMC", 5, 1024, Old], ["Good MMC", 5, 10.5, Old]);

        Assert.Equal(["1024", null], Rows(check).Select(row => Field(row, "number")));
        Assert.Equal("metadata.import_cell_not_text", Field(Assert.Single(ErrorsOf(check, 3)), "code"));
    }

    [Fact]
    public async Task One_tax_id_in_two_countries_names_both_customers()
    {
        await using var company = await CompanyAsync("file-countries");
        await company.CreateCustomerAsync("Alfa MMC", TaxId(1));
        var beta = await company.CreateCustomerAsync("Beta LLC", TaxId(2));
        await OwnerAsync($"UPDATE parties.parties SET country = 'GE', tax_id = '{TaxId(1)}' WHERE id = '{beta}'");

        var check = await company.RowsRefusedAsync(
            Customers, $"customer,taxId,amount\nAlfa MMC,{TaxId(1)},5\n", "2|payments.opening_row_party_ambiguous");

        var error = ErrorsOf(check, 2)[0];
        Assert.Equal("taxId", Field(error, "field"));
        Assert.Contains($"2 customers have the tax ID {TaxId(1)}: Alfa MMC, Beta LLC.", Field(error, "message"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_name_twice_as_a_total_is_refused_on_both_rows()
    {
        await using var company = await CompanyAsync("file-twice");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));

        // One of the same name that is not in use any more does not make the name unclear.
        var retired = await company.CreateCustomerAsync("GOOD MMC", TaxId(2));
        await OwnerAsync($"UPDATE parties.parties SET is_active = false WHERE id = '{retired}'");

        await company.RowsRefusedAsync(
            Customers, $"customer,taxId,amount\nGood MMC,,5\nOther,{TaxId(1)},5\n", "2|payments.opening_debt_duplicate", "3|payments.opening_debt_duplicate");
    }

    [Theory]
    [InlineData(Customers, "payments.old_debts_vat_payer")]
    [InlineData(Suppliers, "payments.supplier_debts_vat_payer")]
    public async Task The_company_is_asked_before_its_file(string side, string vatPayer)
    {
        await using var company = await CompanyAsync("file-gates", nonPayer: false, start: false);

        await BothRefusedAsync(HttpStatusCode.Conflict, "payments.start_date_missing");
        await company.StartedAsync(Start);
        await BothRefusedAsync(HttpStatusCode.Conflict, vatPayer);

        // No payer on the start date, and one today.
        await company.StopVatAsync(Text(Start.AddDays(-400)));
        await company.VatStatusAsync(Text(Start.AddDays(2)), isPayer: true);
        await BothRefusedAsync(HttpStatusCode.Conflict, vatPayer);
        await company.StopVatAsync(Text(Start.AddDays(3)));
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await company.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = Text(Start) })).StatusCode);
        await BothRefusedAsync(HttpStatusCode.BadRequest, "identity.period_closed");

        async Task BothRefusedAsync(HttpStatusCode status, string code)
        {
            // The file is not even a file, so an answer about it would mean the company was not asked first.
            await RefusedAsync(CheckAsync(company.Client, side, "nonsense\n1\n"), status, code);
            await RefusedAsync(LoadAsync(company.Client, side, "nonsense\n1\n"), status, code);
        }
    }

    [Fact]
    public async Task A_company_outside_azerbaijan_and_ukraine_has_no_old_debts_to_load()
    {
        await using var company = await CompanyAsync("file-country", "PL", "PLN");

        await RefusedAsync(
            CheckAsync(company.Client, Customers, "customer,amount\nA,1\n"), HttpStatusCode.Conflict, "payments.old_debts_country_unsupported");
    }

    [Theory]
    [InlineData(Customers, "customer")]
    [InlineData(Suppliers, "supplier")]
    public async Task What_is_not_a_file_of_debts_is_refused_as_a_whole(string side, string party)
    {
        await using var company = await CompanyAsync("file-whole");

        await RefusedAsync(CheckAsync(company.Client, side, $"{party},Saldo\nA,1\n"), HttpStatusCode.BadRequest, "metadata.import_header_invalid");
        await RefusedAsync(CheckAsync(company.Client, side, "amount\n1\n"), HttpStatusCode.BadRequest, "metadata.import_header_invalid");
        await RefusedAsync(CheckAsync(company.Client, side, $"{party},amount,Borc\nA,1,2\n"), HttpStatusCode.BadRequest, "metadata.import_header_invalid");
        await RefusedAsync(
            SendAsync(company.Client, side + "/import", [1, 2, 3], "application/json"),
            HttpStatusCode.UnsupportedMediaType, "metadata.import_type_unsupported");
        await RefusedAsync(LoadAsync(company.Client, side, $"{party},amount\nA,0\n"), HttpStatusCode.BadRequest, "payments.opening_file_empty");
        await RefusedAsync(
            SendAsync(company.Client, side + "/import/apply", "x"u8.ToArray()), HttpStatusCode.BadRequest, "payments.key_required");
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await CheckAsync(company.Client, side, $"{party},amount\n" + string.Concat(Enumerable.Repeat("A,1\n", 2_001)))).StatusCode);
    }

    [Theory]
    [InlineData(Customers, "en")]
    [InlineData(Customers, "az")]
    [InlineData(Customers, "uk")]
    [InlineData(Customers, "pl")]
    [InlineData(Suppliers, "en")]
    [InlineData(Suppliers, "az")]
    [InlineData(Suppliers, "uk")]
    [InlineData(Suppliers, "pl")]
    public async Task The_template_of_every_language_is_read_back(string side, string language)
    {
        await using var company = await CompanyAsync("file-template");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));
        await SupplierAsync(company, "Good MMC", TaxId(2));

        using var workbook = new XLWorkbook(new MemoryStream(await company.Client.GetByteArrayAsync($"{side}/import/template?language={language}", Ct)));
        var sheet = workbook.Worksheet(1);
        Assert.Equal(side == Customers ? 6 : 3, sheet.LastColumnUsed()!.ColumnNumber());
        Assert.Equal(side == Customers, workbook.Worksheet(2).CellsUsed().Any(cell => cell.GetString().Contains(Total, StringComparison.Ordinal)));
        sheet.Cell(2, 1).Value = "Good MMC";
        sheet.Cell(2, 3).Value = 12.5;
        using var filled = new MemoryStream();
        workbook.SaveAs(filled);

        using var response = await SendAsync(company.Client, side + "/import", filled.ToArray(), Xlsx);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith(
            "rows=1 toSave=1 empty=0 invalid=0", Counts(await response.Content.ReadFromJsonAsync<JsonElement>(Ct)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Customers, "customer", "", null)]
    [InlineData(Customers, "customer", "payments.read", "5.00")]
    [InlineData(Suppliers, "supplier", "payments.out", null)]
    [InlineData(Suppliers, "supplier", "inventory.cost.read", null)]
    [InlineData(Suppliers, "supplier", "payments.out inventory.cost.read", "5.00")]
    public async Task The_sum_already_written_is_shown_only_to_who_may_read_it(string side, string party, string rights, string? shown)
    {
        await using var company = await CompanyAsync("file-sums");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));
        await SupplierAsync(company, "Good MMC", TaxId(2));
        var file = $"{party},amount\nGood MMC,5\n";
        await company.LoadedAsync(side, file);
        var email = $"file-loader-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, ["Warehouse"])).StatusCode);
        await company.Handler.AcceptInvitationAsync(email);
        await LocationScopeSetup.GrantAsync(
            company.Handler, company.Client, email, ["payments.opening", .. rights.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);
        var member = company.Handler.NewBrowser();
        await BffHarness.LoginAsync(member, email);

        using var response = await CheckAsync(member, side, file);

        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(shown, Field(Assert.Single(ErrorsOf(await response.Content.ReadFromJsonAsync<JsonElement>(Ct), 2)), "standing"));
    }

    [Theory]
    [InlineData(Customers, "customer")]
    [InlineData(Suppliers, "supplier")]
    public async Task Only_an_administrator_loads_and_another_companys_names_are_not_found(string side, string party)
    {
        await using var company = await CompanyAsync("file-rights");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));
        await SupplierAsync(company, "Good MMC", TaxId(2));
        var email = $"file-member-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, ["Accountant"])).StatusCode);
        await company.Handler.AcceptInvitationAsync(email);
        var member = company.Handler.NewBrowser();
        await BffHarness.LoginAsync(member, email);
        var file = $"{party},taxId,amount\nGood MMC,,5\nGood,{TaxId(side == Customers ? 1 : 2)},5\n";

        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(side + "/import/template", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await CheckAsync(member, side, file)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await LoadAsync(member, side, file)).StatusCode);

        await using var other = await CompanyAsync("file-other");
        var check = await other.RowsRefusedAsync(side, file, $"2|payments.{party}_not_found", $"3|payments.{party}_not_found");
        Assert.DoesNotContain("nearest", check.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_repeated_key_is_answered_again_and_writes_nothing_new()
    {
        await using var company = await CompanyAsync("file-key");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));
        const string File = "customer,amount\nGood MMC,5\n";
        var key = Guid.NewGuid().ToString("N");
        var first = string.Empty;

        await company.TrackedAsync(async () => first = await (await LoadAsync(company.Client, Customers, File, key)).Content.ReadAsStringAsync(Ct));
        using var again = await LoadAsync(company.Client, Customers, File, key);

        Assert.Equal((HttpStatusCode.OK, first), (again.StatusCode, await again.Content.ReadAsStringAsync(Ct)));
        Assert.Single(await SavedAsync(company));
    }

    [Theory]
    [InlineData(Customers, "customer")]
    [InlineData(Suppliers, "supplier")]
    public async Task A_debt_typed_while_a_file_is_loading_is_not_written_twice(string side, string party)
    {
        await using var company = await CompanyAsync("file-race");
        var customer = await company.CreateCustomerAsync("Good MMC", TaxId(1));
        var supplier = await SupplierAsync(company, "Good MMC", TaxId(2));
        var file = $"{party},amount\nGood MMC,5\n";

        // Both have checked their debt before either may write it.
        var answers = await CustomerOpeningDebtTests.QueuedAsync(
            company,
            $"{(side == Customers ? "opening_debts" : "supplier_opening_debts")}:{company.Tenant.Value}",
            () => side == Customers
                ? CustomerOpeningDebtTests.SaveAsync(company.Client, CustomerOpeningDebtTests.Line(customer, Total, "5.00"))
                : company.OweAsync((supplier, "5.00")),
            () => LoadAsync(company.Client, side, file));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity], answers.Select(answer => answer.StatusCode));
        Assert.Equal("metadata.import_rows_invalid", await SalesHarness.CodeOf(answers[1]));
        Assert.Single((await ReadAsync(company, side)).GetProperty("rows").EnumerateArray());
    }

    /// <summary>GH #1792: after its own load was refused, the file is checked again without asking for the reading slot.</summary>
    [Theory]
    [InlineData(Customers, "customer", "payments.opening_debt_duplicate")]
    [InlineData(Suppliers, "supplier", "payments.supplier_debt_exists")]
    public async Task A_refused_load_names_its_rows_while_another_file_is_being_read(string side, string party, string fault)
    {
        await using var company = await CompanyAsync("file-slot");
        var customer = await company.CreateCustomerAsync("Good MMC", TaxId(1));
        var supplier = await SupplierAsync(company, "Good MMC", TaxId(2));
        var slot = host.Harness.Factory.Services.GetRequiredService<ImportSlot>();
        var taken = false;

        try
        {
            // The load has read its file and waits to save it; only then does the other file take the one reading slot.
            var answers = await CustomerOpeningDebtTests.QueuedThenAsync(
                company,
                $"{(side == Customers ? "opening_debts" : "supplier_opening_debts")}:{company.Tenant.Value}",
                () =>
                {
                    taken = slot.TryTake();
                    return Task.CompletedTask;
                },
                () => side == Customers
                    ? CustomerOpeningDebtTests.SaveAsync(company.Client, CustomerOpeningDebtTests.Line(customer, Total, "5.00"))
                    : company.OweAsync((supplier, "5.00")),
                () => LoadAsync(company.Client, side, $"{party},amount\nGood MMC,5\n"));

            Assert.True(taken);
            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity], answers.Select(answer => answer.StatusCode));
            var problem = BffHarness.Json(await answers[1].Content.ReadAsStringAsync(Ct));
            Assert.Equal("metadata.import_rows_invalid", problem.GetProperty("code").GetString());
            var row = Assert.Single(Rows(problem));
            Assert.Equal(
                (2, fault),
                (row.GetProperty("row").GetInt32(), Field(Assert.Single(row.GetProperty("errors").EnumerateArray()), "code")));
        }
        finally
        {
            if (taken)
            {
                slot.Release();
            }
        }
    }

    /// <summary>The columns stay what they were when the file was read, even if the remembered choice behind them is gone by the second check.</summary>
    [Theory]
    [InlineData(Customers, "customer", "payments.opening_debt_duplicate")]
    [InlineData(Suppliers, "supplier", "payments.supplier_debt_exists")]
    public async Task A_refused_load_is_checked_again_with_the_columns_it_was_read_with(string side, string party, string fault)
    {
        await using var company = await CompanyAsync("file-choices");
        var customer = await company.CreateCustomerAsync("Good MMC", TaxId(1));
        var supplier = await SupplierAsync(company, "Good MMC", TaxId(2));
        var file = $"{party},Saldo\nGood MMC,5\n";
        await SentAsync(company.Client, side + "/import?columns=2:amount", file);

        // The load takes "Saldo" for the debt from memory alone, and the memory is emptied while it waits to save.
        var answers = await CustomerOpeningDebtTests.QueuedThenAsync(
            company,
            $"{(side == Customers ? "opening_debts" : "supplier_opening_debts")}:{company.Tenant.Value}",
            () => OwnerAsync($"DELETE FROM metadata.import_choices WHERE tenant_id = '{company.Tenant.Value}'"),
            () => side == Customers
                ? CustomerOpeningDebtTests.SaveAsync(company.Client, CustomerOpeningDebtTests.Line(customer, Total, "5.00"))
                : company.OweAsync((supplier, "5.00")),
            () => LoadAsync(company.Client, side, file));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity], answers.Select(answer => answer.StatusCode));
        var row = Assert.Single(Rows(BffHarness.Json(await answers[1].Content.ReadAsStringAsync(Ct))));
        Assert.Equal(
            (2, fault),
            (row.GetProperty("row").GetInt32(), Field(Assert.Single(row.GetProperty("errors").EnumerateArray()), "code")));
    }

    [Fact]
    public async Task A_load_refused_for_a_change_that_is_gone_again_says_the_books_changed_and_writes_nothing()
    {
        await using var company = await CompanyAsync("file-changed");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));

        // What the second check meets when the change that stopped the save is already undone: no row is wrong.
        host.Saves.Refusal = new Error(
            "payments.opening_debt_duplicate", "Written meanwhile.", Extensions: new Dictionary<string, object?> { ["line"] = 1 });
        try
        {
            await RefusedAsync(
                LoadAsync(company.Client, Customers, "customer,amount\nGood MMC,5\n"),
                HttpStatusCode.Conflict,
                "payments.opening_file_books_changed");
        }
        finally
        {
            host.Saves.Refusal = null;
        }

        Assert.Empty(await SavedAsync(company));
    }

    [Theory]
    [InlineData(Customers, "customer")]
    [InlineData(Suppliers, "supplier")]
    public async Task Of_two_loads_at_once_one_writes(string side, string party)
    {
        await using var company = await CompanyAsync("file-two");
        await company.CreateCustomerAsync("Good MMC", TaxId(1));
        await SupplierAsync(company, "Good MMC", TaxId(2));
        var file = $"{party},amount\nGood MMC,5\n";

        var answers = await Task.WhenAll(LoadAsync(company.Client, side, file), LoadAsync(company.Client, side, file));

        // The other finds the load still running, or its debt written.
        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.OK);
        Assert.Single(answers, answer => answer.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity);
        Assert.Single((await ReadAsync(company, side)).GetProperty("rows").EnumerateArray());
    }

    [Theory]
    [InlineData(Customers, "customer", "opening-debts")]
    [InlineData(Suppliers, "supplier", "supplier-opening-debts")]
    public async Task While_one_file_is_loading_another_is_not_begun(string side, string party, string resource)
    {
        await using var company = await CompanyAsync("file-running");
        await using var running = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            running, $"SELECT pg_advisory_lock(hashtext('erpcore.import'), hashtext('{company.Tenant.Value}|{resource}'))", Ct);

        await RefusedAsync(LoadAsync(company.Client, side, $"{party},amount\nA,1\n"), HttpStatusCode.Conflict, "metadata.import_running");
    }

    [Fact]
    public async Task The_rows_of_a_supplier_are_added_up_into_one_debt()
    {
        await using var company = await CompanyAsync("file-supplier");
        await company.CreateCustomerAsync("Only Buys MMC", TaxId(1));
        var alfa = await SupplierAsync(company, "Alfa MMC", TaxId(2));
        var beta = await SupplierAsync(company, "Beta MMC", TaxId(3));
        var file = "Təchizatçı,VÖEN,Borc,Sənədin nömrəsi,Tarix\n"
            + $"Alfa MMC,,100.10,Q-1,{Old}\n"
            + $"Whoever,{TaxId(2)},\"50,20\",Q-2,not a date\n"
            + "beta mmc,,7,,\n"
            + "Nobody,,0,,\n";

        var check = await company.CheckedAsync(Suppliers, file);

        Assert.Equal("rows=4 toSave=3 empty=1 invalid=0 filled=0 parties=2 amount=157.30", Counts(check));
        Assert.True(check.GetProperty("documentsNotKept").GetBoolean());
        Assert.Equal(
            ["Alfa MMC 2 150.30", "Beta MMC 1 7.00"],
            check.GetProperty("suppliers").EnumerateArray().Select(own => $"{Field(own, "supplierName")} {own.GetProperty("rows")} {Field(own, "amount")}"));

        await company.LoadedAsync(Suppliers, file);

        Assert.Equal(["150.30", "opening 150.30 0.00 150.30"], await company.DebtAsync(alfa));
        Assert.Equal(["7.00", "opening 7.00 0.00 7.00"], await company.DebtAsync(beta));
        await company.AssertOwedAsBookedAsync("157.30");

        var again = await company.RowsRefusedAsync(
            Suppliers,
            file + "Only Buys MMC,,1,,\nAlfa,,1,,\nAlfa MMC,,-1,,\n",
            "2|payments.supplier_debt_exists", "3|payments.supplier_debt_exists", "4|payments.supplier_debt_exists",
            "6|payments.supplier_not_found", "7|payments.supplier_not_found", "8|payments.opening_row_negative", "8|payments.supplier_debt_exists");
        Assert.Equal("150.30", Field(ErrorsOf(again, 2)[0], "standing"));
        Assert.Contains("Alfa MMC is already written", Field(ErrorsOf(again, 2)[0], "message"), StringComparison.Ordinal);
        Assert.Equal("Alfa MMC", Field(ErrorsOf(again, 7)[0], "nearest"));
    }

    [Theory]
    [InlineData("Təchizatçının adı")]
    [InlineData("Malsatanın adı")]
    public async Task A_supplier_debt_file_is_read_by_what_other_programs_head_the_name_with(string heading)
    {
        await using var company = await CompanyAsync("file-name-heading");
        await SupplierAsync(company, "Alfa MMC", TaxId(1));

        var check = await company.CheckedAsync(Suppliers, $"{heading},Borc\nAlfa MMC,5\n");

        Assert.Equal("rows=1 toSave=1 empty=0 invalid=0 filled=0 parties=1 amount=5.00", Counts(check));
    }

    [Fact]
    public async Task Rows_that_add_up_to_more_than_the_books_hold_are_refused()
    {
        await using var company = await CompanyAsync("file-sum");
        await SupplierAsync(company, "Alfa MMC", TaxId(1));

        await company.RowsRefusedAsync(
            Suppliers,
            "supplier,amount\nAlfa MMC,9999999999999999.99\nAlfa MMC,9999999999999999.99\n",
            "2|payments.amount_invalid", "3|payments.amount_invalid");
    }

    [Fact]
    public async Task An_amount_with_one_mark_and_three_digits_is_never_saved_as_a_thousandth()
    {
        await using var company = await CompanyAsync("file-mark");
        await company.CreateCustomerAsync("Sahil Kafe MMC", TaxId(1));
        const string Mark = "payments.opening_row_amount_mark";

        var check = await company.RowsRefusedAsync(Customers, "customer,amount\nSahil Kafe MMC,\"1,250\"\n", $"2|{Mark}");

        var error = Assert.Single(ErrorsOf(check, 2));
        Assert.Equal(("1,250", "amount"), (Field(error, "typed"), Field(error, "field")));
        Assert.Equal(["1250", "1.25"], error.GetProperty("meant").EnumerateArray().Select(meant => meant.GetString()));
        Assert.Empty(await SavedAsync(company));

        var text = await BookAsync(company, Customers, ["customer", "amount"], ["Sahil Kafe MMC", "1.250"]);
        Assert.Equal(Mark, Field(Assert.Single(ErrorsOf(text, 2)), "code"));
        var number = await BookAsync(company, Customers, ["customer", "amount"], ["Sahil Kafe MMC", 1.25m]);
        Assert.Empty(ErrorsOf(number, 2));
        Assert.Equal("1.25", Field(Rows(number).Single(), "amount"));
    }

    /// <summary>Checks a workbook whose cells keep their kind: a number stays a number.</summary>
    private static async Task<JsonElement> BookAsync(SalesHarness company, string side, params object[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("1");
        foreach (var (row, cells) in rows.Index())
        {
            foreach (var (column, cell) in cells.Index())
            {
                sheet.Cell(row + 1, column + 1).Value = XLCellValue.FromObject(cell, CultureInfo.InvariantCulture);
            }
        }

        using var file = new MemoryStream();
        workbook.SaveAs(file);
        using var response = await SendAsync(company.Client, side + "/import", file.ToArray(), Xlsx);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<Guid> SupplierAsync(SalesHarness company, string name, string taxId) =>
        (await CreatedAsync(company.PostJsonAsync(
            "/api/metadata/records/supplier",
            new { data = new Dictionary<string, object?> { ["name"] = name, ["kind"] = "legal", ["country"] = "PL", ["taxId"] = taxId } })))
        .GetProperty("id").GetGuid();

    private static string? Field(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : null;

    private static async Task<JsonElement> ReadAsync(SalesHarness company, string path)
    {
        using var response = await company.Client.GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>The old debts of customers that stand, by name and number.</summary>
    private static async Task<List<string>> SavedAsync(SalesHarness company) =>
    [
        .. (await ReadAsync(company, Customers)).GetProperty("rows").EnumerateArray()
            .Select(row =>
                $"{Field(row, "customerName")} {Field(row, "number")} {Field(row, "documentDate")} {Field(row, "dueDate")} {Field(row, "amount")} {Field(row, "books")}")
            .OrderBy(row => row.Replace('İ', 'I'), StringComparer.Ordinal),
    ];

    private async Task<SalesHarness> CompanyAsync(
        string prefix, string country = "AZ", string currency = "AZN", bool nonPayer = true, bool start = true)
    {
        var company = SalesHarness.OnHost(host.Harness, prefix, country, currency, taxId: country == "AZ" ? "1400057421" : "1111111111");
        await company.InitializeAsync();
        if (nonPayer)
        {
            await company.StopVatAsync(Text(Start.AddDays(-400)));
        }

        if (start)
        {
            await company.StartedAsync(Start);
        }

        return company;
    }

    private async Task OwnerAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, sql, Ct));
    }
}
