using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Reporting.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// The list exports over <see cref="GoldenCompany"/>: every list downloads as a BOM-prefixed CSV and as an XLSX holding its own
/// rows, a formula-like customer name is carried as text, each download is audited, the list's read permission and
/// <c>reporting.export</c> are both required, and another company's files hold none of the golden rows.
/// </summary>
public sealed class ListExportTests(PostgresFixture postgres, GoldenCompany golden)
    : IAsyncLifetime, IClassFixture<GoldenCompany>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => golden.EnsureAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>Each list's export route, its first column header, and a value of the golden company that must be in its file.</summary>
    private Dictionary<string, (string Header, string Golden)> Lists() => new()
    {
        ["/api/inventory/warehouses/export"] = ("Id", golden.Data.Warehouse.ToString()),
        ["/api/inventory/movements/export"] = ("Occurred at", golden.Data.Goods.ToString()),
        ["/api/inventory/counts/export"] = ("Id", string.Empty),
        ["/api/payments/payments/export"] = ("Id", golden.Data.Invoice.ToString()),
        ["/api/catalog/price-lists/export"] = ("Id", string.Empty),
        ["/api/catalog/vat-rates/export"] = ("Code", "23"),
        ["/api/metadata/records/customer/export"] = ("Id", golden.Data.OtherCustomer.ToString()),
        ["/api/sales/orders/export"] = ("Id", string.Empty),
        ["/api/sales/invoices/export"] = ("Id", golden.Data.CreditNote.ToString()),
    };

    [Fact]
    public async Task Every_list_downloads_as_a_bom_csv_and_an_xlsx_with_its_own_rows()
    {
        foreach (var (path, (header, value)) in Lists())
        {
            var csv = await golden.Sales.Client.GetAsync($"{path}?format=csv", Ct);
            Assert.True(csv.StatusCode == HttpStatusCode.OK, $"{path} csv: {(int)csv.StatusCode} {await csv.Content.ReadAsStringAsync(Ct)}");
            Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
            var bytes = await csv.Content.ReadAsByteArrayAsync(Ct);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
            var text = Encoding.UTF8.GetString(bytes[3..]);
            Assert.True(text.StartsWith($"{header},", StringComparison.Ordinal), $"{path} csv header:\n{text}");
            Assert.True(text.Contains(value, StringComparison.Ordinal), $"{path} csv lacks '{value}':\n{text}");

            var xlsx = await golden.Sales.Client.GetAsync($"{path}?format=xlsx", Ct);
            Assert.True(xlsx.StatusCode == HttpStatusCode.OK, $"{path} xlsx: {(int)xlsx.StatusCode}");
            using var stream = new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync(Ct));
            using var workbook = new XLWorkbook(stream);
            Assert.Equal(header, workbook.Worksheet(1).Cell(1, 1).GetString());
        }
    }

    [Fact]
    public async Task The_movement_and_invoice_exports_carry_the_amounts_of_the_list()
    {
        var invoices = Csv(await golden.Sales.Client.GetAsync("/api/sales/invoices/export?kind=invoice&format=csv", Ct));
        var invoice = Assert.Single(invoices.Skip(1), line => line.StartsWith(golden.Data.Invoice.ToString(), StringComparison.Ordinal));
        Assert.Contains(",70.00,", invoice, StringComparison.Ordinal);
        Assert.DoesNotContain(golden.Data.CreditNote.ToString(), string.Join('\n', invoices), StringComparison.Ordinal);

        var payments = Csv(await golden.Sales.Client.GetAsync(
            $"/api/payments/payments/export?invoiceId={golden.Data.Invoice}&format=csv",
            Ct));
        var payment = Assert.Single(payments.Skip(1));
        Assert.Equal("Id,Kind,Invoice id,Payment date,Method", string.Join(',', payments[0].Split(',')[..5]));
        Assert.Contains($",payment,{golden.Data.Invoice},", payment, StringComparison.Ordinal);
        Assert.Contains(",2026-02-05,", payment, StringComparison.Ordinal);
        Assert.Contains(",30.00,", payment, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_formula_like_customer_name_is_text_in_both_files()
    {
        var csv = await golden.Sales.Client.GetAsync("/api/metadata/records/customer/export?format=csv", Ct);
        var text = Encoding.UTF8.GetString((await csv.Content.ReadAsByteArrayAsync(Ct))[3..]);
        Assert.Contains(",'=cmd Sp. z o.o.,", text, StringComparison.Ordinal);
        Assert.DoesNotContain(",=cmd", text, StringComparison.Ordinal);

        var xlsx = await golden.Sales.Client.GetAsync("/api/metadata/records/customer/export?format=xlsx", Ct);
        using var stream = new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync(Ct));
        using var workbook = new XLWorkbook(stream);
        var cell = workbook.Worksheet(1).CellsUsed().Single(cell => cell.GetString().Contains("cmd Sp.", StringComparison.Ordinal));
        Assert.False(cell.HasFormula);
        Assert.Equal(XLDataType.Text, cell.DataType);
        Assert.Equal("'=cmd Sp. z o.o.", cell.GetString());
    }

    [Fact]
    public async Task Each_download_writes_one_audit_row_and_a_refused_format_writes_none()
    {
        const string Query =
            "SELECT count(*) FROM audit.entries WHERE tenant_id = '{0}' AND entity_type = 'payments.payments' AND action = 'export' AND changes->>'format' = 'xlsx'";
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var sql = string.Format(System.Globalization.CultureInfo.InvariantCulture, Query, golden.Sales.Tenant.Value);
        var before = await TestDatabase.CountAsync(owner, sql, Ct);

        var export = await golden.Sales.Client.GetAsync("/api/payments/payments/export?format=xlsx", Ct);
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal(before + 1, await TestDatabase.CountAsync(owner, sql, Ct));

        var details = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{golden.Sales.Tenant.Value}' AND entity_type = 'payments.payments' ORDER BY occurred_at DESC LIMIT 1",
            Ct);
        using var document = JsonDocument.Parse(Assert.Single(details));
        Assert.Equal(1, document.RootElement.GetProperty("rowCount").GetInt32());

        var refused = await golden.Sales.Client.GetAsync("/api/payments/payments/export?format=pdf", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(
            "reporting.format_invalid",
            (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.Equal(before + 1, await TestDatabase.CountAsync(owner, sql, Ct));
    }

    [Fact]
    public async Task The_session_names_the_permissions_of_the_member_in_the_current_company()
    {
        string[] granted = [SalesPermissions.Read, PaymentsPermissions.Read];
        await AsMemberAsync("session-permissions", granted, async browser =>
        {
            var user = await browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
            Assert.Equal(
                granted.Order(StringComparer.Ordinal),
                user.GetProperty("permissions").EnumerateArray().Select(value => value.GetString()));
        });
    }

    private static readonly string[] ReadableLists =
        ["/api/payments/payments", "/api/sales/orders", "/api/sales/invoices", "/api/metadata/records/customer"];

    [Fact]
    public async Task The_list_read_permission_alone_reads_the_list_but_cannot_export_it()
    {
        string[] reads = [PaymentsPermissions.Read, SalesPermissions.Read, PartiesPermissions.Read];
        await AsMemberAsync("exports-read-only", reads, async browser =>
        {
            foreach (var list in ReadableLists)
            {
                var read = await browser.GetAsync(list, Ct);
                Assert.True(read.StatusCode == HttpStatusCode.OK, $"{list}: {(int)read.StatusCode}");
                var export = await browser.GetAsync($"{list}/export?format=csv", Ct);
                Assert.True(export.StatusCode == HttpStatusCode.Forbidden, $"{list}/export: {(int)export.StatusCode}");
            }
        });
    }

    [Fact]
    public async Task The_export_permission_alone_cannot_export_a_list()
    {
        await AsMemberAsync("exports-export-only", [ReportingPermissions.Export], async browser =>
        {
            foreach (var path in Lists().Keys)
            {
                var response = await browser.GetAsync($"{path}?format=csv", Ct);
                Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{path}: {(int)response.StatusCode}");
            }
        });
    }

    [Fact]
    public async Task Another_company_exports_none_of_the_golden_rows()
    {
        var other = await golden.OpenCompanyAsync(postgres, "exports-other");
        try
        {
            string[] leaks =
            [
                "=cmd Sp. z o.o.",
                "Beta Ltd",
                golden.Data.Warehouse.ToString(),
                golden.Data.Goods.ToString(),
                golden.Data.Invoice.ToString(),
                golden.Data.CreditNote.ToString(),
                golden.Data.Customer.ToString(),
            ];
            foreach (var path in Lists().Keys)
            {
                var csv = await other.Client.GetAsync($"{path}?format=csv", Ct);
                Assert.True(csv.StatusCode == HttpStatusCode.OK, $"{path}: {(int)csv.StatusCode}");
                var text = Encoding.UTF8.GetString((await csv.Content.ReadAsByteArrayAsync(Ct))[3..]);
                foreach (var leak in leaks)
                {
                    Assert.True(!text.Contains(leak, StringComparison.Ordinal), $"{path} leaked '{leak}':\n{text}");
                }
            }
        }
        finally
        {
            await other.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_company_field_keeps_its_precision_and_its_formula_like_label_is_text()
    {
        var company = await golden.OpenCompanyAsync(postgres, "exports-fields");
        try
        {
            var defined = await company.PostJsonAsync(
                "/api/metadata/entities/x_lease/overlay",
                new
                {
                    baseVersion = 0,
                    patch = new object[]
                    {
                        Field("x_name", "string", "=HYPERLINK(\"http://evil\")"),
                        Field("x_rate", "number", "Rate", precision: 6),
                        Field("x_plain", "number", "Plain"),
                        Field("x_fee", "money", "Fee"),
                    },
                });
            Assert.True(defined.StatusCode == HttpStatusCode.Created, await defined.Content.ReadAsStringAsync(Ct));
            var created = await company.PostJsonAsync(
                "/api/metadata/records/x_lease",
                new
                {
                    data = new Dictionary<string, object?>
                    {
                        ["x_name"] = "Lease 1",
                        ["x_rate"] = "1.123456",
                        ["x_plain"] = "0.000001",
                        ["x_fee"] = new { amount = "12.34", currency = "PLN" },
                    },
                });
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));

            var lines = Csv(await company.Client.GetAsync("/api/metadata/records/x_lease/export?format=csv", Ct));
            // The label is guarded like a cell ('=…), then quoted because it holds a quote.
            Assert.StartsWith("Id,\"'=HYPERLINK(\"\"http://evil\"\")\",Rate,Plain,Fee,Fee currency,", lines[0], StringComparison.Ordinal);
            Assert.DoesNotContain(",=HYPERLINK", lines[0], StringComparison.Ordinal);
            Assert.DoesNotContain(",\"=HYPERLINK", lines[0], StringComparison.Ordinal);
            var row = Assert.Single(lines.Skip(1));
            Assert.Contains(",1.123456,0.000001,12.34,PLN,", row, StringComparison.Ordinal);

            var xlsx = await company.Client.GetAsync("/api/metadata/records/x_lease/export?format=xlsx", Ct);
            using var stream = new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync(Ct));
            using var workbook = new XLWorkbook(stream);
            var sheet = workbook.Worksheet(1);
            Assert.False(sheet.Cell(1, 2).HasFormula);
            Assert.Equal(1.123456, sheet.Cell(2, 3).GetDouble());
            Assert.Equal("#,##0.000000", sheet.Cell(2, 3).Style.NumberFormat.Format);
            Assert.Equal(0.000001, sheet.Cell(2, 4).GetDouble());
            Assert.Equal(12.34, sheet.Cell(2, 5).GetDouble());
            Assert.Equal("#,##0.00", sheet.Cell(2, 5).Style.NumberFormat.Format);
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    private static object Field(string name, string type, string label, int? precision = null)
    {
        var value = new Dictionary<string, object?> { ["name"] = name, ["type"] = type, ["label"] = new { en = label } };
        if (precision is { } digits)
        {
            value["precision"] = digits;
        }

        return new { op = "add", path = "/customFields/-", value };
    }

    private static List<string> Csv(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = response.Content.ReadAsByteArrayAsync(Ct).GetAwaiter().GetResult();
        return [.. Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).SelectMany(line => line.Split('\n', StringSplitOptions.RemoveEmptyEntries))];
    }

    /// <summary>A member of a fresh company whose only role holds exactly <paramref name="permissions"/>, signed in in a browser of its own.</summary>
    private async Task AsMemberAsync(string prefix, string[] permissions, Func<HttpClient, Task> act)
    {
        var company = await golden.OpenCompanyAsync(postgres, prefix);
        HttpClient? browser = null;
        try
        {
            var role = await CreateRoleAsync(company.Tenant, permissions);
            var email = $"{prefix}-{Guid.NewGuid():N}@example.com";
            Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, new[] { role })).StatusCode);
            await company.Handler.AcceptInvitationAsync(company.Client, email);

            browser = company.Handler.NewBrowser();
            await BffHarness.LoginAsync(browser, email);
            var user = await browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
            Assert.Equal(email, user.GetProperty("email").GetString());

            await act(browser);
        }
        finally
        {
            browser?.Dispose();
            await company.DisposeAsync();
        }
    }

    private async Task<string> CreateRoleAsync(TenantId tenant, string[] permissions)
    {
        var name = $"r-{Guid.NewGuid():N}";
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{tenant.Value}', '{name}')",
                Ct));
        foreach (var permission in permissions)
        {
            Assert.Equal(
                1,
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{name}'",
                    Ct));
        }
        return name;
    }
}
