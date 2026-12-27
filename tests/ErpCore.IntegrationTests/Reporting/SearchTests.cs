using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// <c>GET /api/search</c> over <see cref="GoldenCompany"/>: each kind found by what a person types, at most five of a kind, a kind the
/// caller may not read absent, and a second company that finds none of the golden records.
/// </summary>
public sealed class SearchTests(PostgresFixture postgres, GoldenCompany golden)
    : IAsyncLifetime, IClassFixture<GoldenCompany>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] AllKinds = ["customers", "suppliers", "products", "documents"];

    public ValueTask InitializeAsync() => golden.EnsureAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_document_is_found_by_its_number_with_its_kind()
    {
        var invoiceNumber = await NumberOfAsync(golden.Sales.Client, golden.Data.Invoice);
        var creditNumber = await NumberOfAsync(golden.Sales.Client, golden.Data.CreditNote);

        var invoice = Hits(await SearchAsync(golden.Sales.Client, invoiceNumber), "documents")
            .Single(hit => hit.GetProperty("id").GetGuid() == golden.Data.Invoice);
        Assert.Equal("invoice", invoice.GetProperty("kind").GetString());
        Assert.Equal(invoiceNumber, invoice.GetProperty("number").GetString());
        Assert.Equal("2026-01-31", invoice.GetProperty("date").GetString());
        var customer = await golden.Sales.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/customer/{golden.Data.Customer}", Ct);
        Assert.Equal(customer.GetProperty("data").GetProperty("name").GetString(), invoice.GetProperty("name").GetString());

        var credit = Hits(await SearchAsync(golden.Sales.Client, creditNumber.ToLowerInvariant()), "documents")
            .Single(hit => hit.GetProperty("id").GetGuid() == golden.Data.CreditNote);
        Assert.Equal("credit_note", credit.GetProperty("kind").GetString());
    }

    [Fact]
    public async Task A_customer_is_found_by_name_or_tax_id_and_is_not_a_supplier()
    {
        var byName = await SearchAsync(golden.Sales.Client, "beta");
        var hit = Assert.Single(Hits(byName, "customers"));
        Assert.Equal(golden.Data.OtherCustomer, hit.GetProperty("id").GetGuid());
        Assert.Equal("Beta Ltd", hit.GetProperty("name").GetString());
        Assert.Empty(Hits(byName, "suppliers"));

        var byTaxId = await SearchAsync(golden.Sales.Client, "5252248481");
        Assert.Equal(golden.Data.OtherCustomer, Assert.Single(Hits(byTaxId, "customers")).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task A_product_is_found_by_code_or_name()
    {
        var byCode = await SearchAsync(golden.Sales.Client, "p-free");
        var product = Assert.Single(Hits(byCode, "products"));
        Assert.Equal(golden.Data.FreeProduct, product.GetProperty("id").GetGuid());
        Assert.Equal("P-FREE", product.GetProperty("code").GetString());

        // Every golden product is a "Widget": by name, all three, ordered by code.
        var byName = Hits(await SearchAsync(golden.Sales.Client, "widget"), "products");
        Assert.Equal(["P-1", "P-FREE", "S-1"], byName.Select(hit => hit.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task A_product_marked_for_deletion_is_still_found_and_says_so()
    {
        var company = await golden.OpenCompanyAsync(postgres, "search-marked");
        try
        {
            await company.CreateProductAsync("MRK-1");
            await company.CreateProductAsync("MRK-2");
            var created = Hits(await SearchAsync(company.Client, "mrk-"), "products");
            var marked = created[1].GetProperty("id").GetGuid();
            var response = await company.PostJsonAsync($"/api/catalog/products/{marked}/mark-for-deletion", new { });
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

            var hits = Hits(await SearchAsync(company.Client, "mrk-"), "products");

            Assert.Equal([false, true], hits.Select(hit => hit.GetProperty("markedForDeletion").GetBoolean()));
            Assert.All(hits, hit => Assert.True(hit.GetProperty("isActive").GetBoolean()));
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_wildcard_in_the_text_is_literal()
    {
        // Unescaped, '%' and '_' would match every name, code and number of the company.
        foreach (var text in new[] { "%", "_" })
        {
            var result = await SearchAsync(golden.Sales.Client, text);
            Assert.All(AllKinds, kind => Assert.Empty(Hits(result, kind)));
        }
    }

    [Fact]
    public async Task A_supplier_is_found_as_a_supplier_only()
    {
        var company = await golden.OpenCompanyAsync(postgres, "search-supplier");
        try
        {
            var supplier = await CreatePartyAsync(company.Client, "supplier", "Zephyr Supply", "1234563218");

            var result = await SearchAsync(company.Client, "ZEPHYR");
            Assert.Equal(supplier, Assert.Single(Hits(result, "suppliers")).GetProperty("id").GetGuid());
            Assert.Empty(Hits(result, "customers"));
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task At_most_five_hits_of_a_kind_come_back()
    {
        var company = await golden.OpenCompanyAsync(postgres, "search-limit");
        try
        {
            for (var index = 1; index <= 6; index++)
            {
                await company.CreateProductAsync($"LIM-{index}");
            }

            var hits = Hits(await SearchAsync(company.Client, "lim-"), "products");
            Assert.Equal(["LIM-1", "LIM-2", "LIM-3", "LIM-4", "LIM-5"], hits.Select(hit => hit.GetProperty("code").GetString()));
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task Blank_overlong_or_control_character_text_is_refused()
    {
        foreach (var (query, code) in new[]
                 {
                     ("", "search.query_required"),
                     ("q=%20%20", "search.query_required"),
                     ("q=" + new string('x', 101), "search.query_too_long"),
                     ("q=%00", "search.query_invalid"),
                     ("q=ab%01cd", "search.query_invalid"),
                 })
        {
            var response = await golden.Sales.Client.GetAsync($"/api/search?{query}", Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, await SalesHarness.CodeOf(response));
        }
    }

    [Fact]
    public async Task A_member_without_a_kinds_read_permission_gets_no_hits_of_that_kind()
    {
        var company = await golden.OpenCompanyAsync(postgres, "search-permission");
        HttpClient? browser = null;
        try
        {
            await company.CreateCustomerAsync("Kappa Trade", "1111111111");
            await CreatePartyAsync(company.Client, "supplier", "Kappa Supply", "1234563218");
            await company.CreateProductAsync("KAP-1");

            // The admin sees the customer, the supplier and the product.
            var admin = await SearchAsync(company.Client, "kap");
            Assert.Single(Hits(admin, "customers"));
            Assert.Single(Hits(admin, "suppliers"));
            Assert.Single(Hits(admin, "products"));

            // catalog.read only: the product, no customers or suppliers at all, not even an empty list, and of the documents the price
            // documents alone, of which there is none.
            browser = await MemberAsync(company, CatalogPermissions.Read);
            var member = await SearchAsync(browser, "kap");
            Assert.Single(Hits(member, "products"));
            Assert.False(member.TryGetProperty("customers", out _), member.ToString());
            Assert.False(member.TryGetProperty("suppliers", out _), member.ToString());
            Assert.Empty(Hits(member, "documents"));
            browser.Dispose();

            // parties.read only: the customer and the supplier, and no products or documents.
            browser = await MemberAsync(company, PartiesPermissions.Read);
            var parties = await SearchAsync(browser, "kap");
            Assert.Single(Hits(parties, "customers"));
            Assert.Single(Hits(parties, "suppliers"));
            Assert.False(parties.TryGetProperty("products", out _), parties.ToString());
            Assert.False(parties.TryGetProperty("documents", out _), parties.ToString());
        }
        finally
        {
            browser?.Dispose();
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_second_company_finds_none_of_the_golden_records()
    {
        var invoiceNumber = await NumberOfAsync(golden.Sales.Client, golden.Data.Invoice);
        var other = await golden.OpenCompanyAsync(postgres, "search-other");
        try
        {
            // Each text finds its record in the golden company, so an empty answer below is isolation, not a miss.
            foreach (var (text, kind) in new[] { (invoiceNumber, "documents"), ("=cmd", "customers"), ("5252248481", "customers"), ("P-FREE", "products") })
            {
                Assert.NotEmpty(Hits(await SearchAsync(golden.Sales.Client, text), kind));

                var result = await SearchAsync(other.Client, text);
                Assert.All(AllKinds, each => Assert.True(Hits(result, each).Count == 0, $"'{text}' leaked into {each}: {result}"));
            }
        }
        finally
        {
            await other.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_customer_named_with_the_Azerbaijani_I_is_found_by_the_dotless_i()
    {
        var company = await golden.OpenCompanyAsync(postgres, "search-az-customer");
        try
        {
            // PostgreSQL pairs I with i, never with ı, so a plain ILIKE missed QIZIL for qızıl.
            var customer = await company.CreateCustomerAsync("QIZIL MMC", "1111111111");

            Assert.Equal(customer, Assert.Single(Hits(await SearchAsync(company.Client, "qızıl"), "customers")).GetProperty("id").GetGuid());
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_supplier_named_with_the_Azerbaijani_I_is_found_by_the_dotted_capital()
    {
        var company = await golden.OpenCompanyAsync(postgres, "search-az-supplier");
        try
        {
            var supplier = await CreatePartyAsync(company.Client, "supplier", "Qızıl Təchizat", "1234563218");

            Assert.Equal(supplier, Assert.Single(Hits(await SearchAsync(company.Client, "QIZIL"), "suppliers")).GetProperty("id").GetGuid());
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_product_coded_with_the_Azerbaijani_I_is_found_by_the_dotless_i()
    {
        var company = await golden.OpenCompanyAsync(postgres, "search-az-product");
        try
        {
            await company.CreateProductAsync("QIZIL-1");

            var hit = Assert.Single(Hits(await SearchAsync(company.Client, "qızıl"), "products"));
            Assert.Equal("QIZIL-1", hit.GetProperty("code").GetString());
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_product_whose_code_or_name_holds_the_Azerbaijani_I_is_found_by_the_capital_I()
    {
        var company = await golden.OpenCompanyAsync(postgres, "search-az-product-stored");
        try
        {
            // The stored text holds ı, which the database never pairs with I: only folding the column, not just the search text, finds them for QIZIL.
            await CreateProductAsync(company, "qızıl-2", "Widget");
            await CreateProductAsync(company, "Z-1", "Qızıl üzük");

            var hits = Hits(await SearchAsync(company.Client, "QIZIL"), "products");
            Assert.Equal(["Z-1", "qızıl-2"], hits.Select(hit => hit.GetProperty("code").GetString()!).Order(StringComparer.Ordinal));
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_deactivated_customer_is_found_and_says_it_is_inactive()
    {
        var company = await golden.OpenCompanyAsync(postgres, "search-inactive");
        try
        {
            var active = await company.CreateCustomerAsync("Lambda Active", "1111111111");
            var inactive = await CreatePartyAsync(company.Client, "customer", "Lambda Closed", "1234563218");
            var record = await company.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/customer/{inactive}", Ct);
            var archived = await company.PutJsonAsync(
                $"/api/metadata/records/customer/{inactive}",
                new
                {
                    version = record.GetProperty("version").GetInt32(),
                    data = new Dictionary<string, object?>
                    {
                        ["name"] = "Lambda Closed",
                        ["kind"] = "legal",
                        ["country"] = "PL",
                        ["taxId"] = "1234563218",
                        ["isActive"] = false,
                    },
                });
            Assert.True(archived.StatusCode == HttpStatusCode.OK, await archived.Content.ReadAsStringAsync(Ct));

            var hits = Hits(await SearchAsync(company.Client, "lambda"), "customers");
            Assert.Equal(2, hits.Count);
            Assert.True(hits.Single(hit => hit.GetProperty("id").GetGuid() == active).GetProperty("isActive").GetBoolean());
            Assert.False(hits.Single(hit => hit.GetProperty("id").GetGuid() == inactive).GetProperty("isActive").GetBoolean());
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    /// <summary>A member of <paramref name="company"/> whose only role holds <paramref name="permission"/>, signed in in a browser of its own.</summary>
    private async Task<HttpClient> MemberAsync(SalesHarness company, string permission)
    {
        var role = await CreateRoleAsync(company.Tenant, permission);
        var email = $"search-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, new[] { role })).StatusCode);
        await company.Handler.AcceptInvitationAsync(company.Client, email);
        var browser = company.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        var user = await browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
        Assert.Equal(email, user.GetProperty("email").GetString());
        return browser;
    }

    private static async Task<JsonElement> SearchAsync(HttpClient client, string text)
    {
        var response = await client.GetAsync($"/api/search?q={Uri.EscapeDataString(text)}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static List<JsonElement> Hits(JsonElement result, string kind)
    {
        Assert.True(result.TryGetProperty(kind, out var hits), $"no '{kind}' in {result}");
        return [.. hits.EnumerateArray()];
    }

    private static async Task<string> NumberOfAsync(HttpClient client, Guid document)
    {
        var view = await client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{document}", Ct);
        var number = view.GetProperty("number").GetString();
        Assert.False(string.IsNullOrEmpty(number));
        return number!;
    }

    private static async Task CreateProductAsync(SalesHarness company, string code, string name)
    {
        var response = await company.PostJsonAsync(
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["name"] = name,
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<Guid> CreatePartyAsync(HttpClient client, string entity, string name, string taxId)
    {
        var response = await BffHarness.PostJsonAsync(
            client,
            $"/api/metadata/records/{entity}",
            new { data = new Dictionary<string, object?> { ["name"] = name, ["kind"] = "legal", ["country"] = "PL", ["taxId"] = taxId } });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>A role of the company holding exactly one permission; there is no route that creates one (see PermissionMatrixTests).</summary>
    private async Task<string> CreateRoleAsync(TenantId tenant, string permission)
    {
        var name = $"r-{Guid.NewGuid():N}";
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{tenant.Value}', '{name}')",
                Ct));
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{name}'",
                Ct));
        return name;
    }
}
