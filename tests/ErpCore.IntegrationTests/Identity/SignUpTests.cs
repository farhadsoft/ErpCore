using System.Globalization;
using ErpCore.Infrastructure.Email;
using System.Net;
using System.Text.RegularExpressions;
using ErpCore.IntegrationTests.Api;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>Sign-up through the real host and database: the company, its first user, the starter roles, and what a duplicate leaves behind.</summary>
public sealed class SignUpTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Password = "Str0ng!Passw0rd#";

    private static readonly SignUpLinks Links = new(
        new Uri("https://erpcore.test/Account/ConfirmEmail"),
        new Uri("https://erpcore.test/Account/Login"),
        new Uri("https://erpcore.test/Account/ForgotPassword"));

    private readonly CapturingEmailTransport _emails = new();
    private ApiFactory _factory = null!;

    public ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(
            postgres,
            ApiFactory.EmptyPluginsDirectory(),
            configureServices: services => services.AddSingleton<IEmailTransport>(_emails));
        _emails.BeforeRead = () => _factory.Services.GetRequiredService<IAccountMail>()
            .WhenSentAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task The_shop_manager_has_every_right_of_sales_and_the_shops_expense()
    {
        var result = await SignUpAsync(new SignUpRequest("Acme", "PL", "PLN", null, NewEmail(), Password));
        Assert.True(result.IsSuccess, result.Error?.Message);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, result.Value, cancellationToken);
        Task<List<string>> RightsAsync(string role) => ListAsync(app, role, cancellationToken);

        var sales = await RightsAsync("Sales");
        var manager = await RightsAsync("Shop manager");

        Assert.NotEmpty(sales);
        Assert.Empty(sales.Except(manager));
        Assert.Equal(["payments.shop_expense"], manager.Except(sales));

        static async Task<List<string>> ListAsync(NpgsqlConnection connection, string role, CancellationToken token) =>
            [.. await TestDatabase.StringsAsync(
                connection,
                $"SELECT p.permission FROM identity.tenant_role_permissions p JOIN identity.tenant_roles r ON r.id = p.role_id WHERE r.name = '{role}'",
                token)];
    }

    [Fact]
    public async Task The_cashier_has_the_rights_of_a_day_at_the_counter_and_no_others()
    {
        var result = await SignUpAsync(new SignUpRequest("Acme", "PL", "PLN", null, NewEmail(), Password));
        Assert.True(result.IsSuccess, result.Error?.Message);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, result.Value, cancellationToken);

        var rights = await TestDatabase.StringsAsync(
            app,
            "SELECT p.permission FROM identity.tenant_role_permissions p JOIN identity.tenant_roles r ON r.id = p.role_id WHERE r.name = 'Cashier'",
            cancellationToken);

        Assert.Equal(
            [
                "catalog.read", "identity.employees.read", "inventory.read", "metadata.definitions.read", "parties.add_customer", "parties.read",
                "payments.read", "payments.refund", "payments.write", "sales.credit", "sales.post",
                "sales.read", "sales.write",
            ],
            rights.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Sign_up_creates_the_company_its_first_admin_and_the_starter_roles()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var email = NewEmail();

        var result = await SignUpAsync(new SignUpRequest("Acme Sp. z o.o.", "PL", "PLN", "PL1234567890", email, Password));

        Assert.True(result.IsSuccess, result.Error?.Message);
        var tenant = result.Value;

        // Read back the way the application reads it: as the runtime role, with the new tenant set.
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, cancellationToken);
        Assert.Equal(["Accountant", "Admin", "Cashier", "Price editor", "Sales", "Shop expenses", "Shop manager", "Warehouse"], await TestDatabase.StringsAsync(app, "SELECT name FROM identity.tenant_roles ORDER BY name", cancellationToken));
        Assert.Equal(["Active"], await TestDatabase.StringsAsync(app, "SELECT status FROM identity.tenant_memberships", cancellationToken));
        Assert.Equal(
            ["Admin"],
            await TestDatabase.StringsAsync(
                app,
                "SELECT r.name FROM identity.membership_roles mr JOIN identity.tenant_roles r ON r.id = mr.role_id",
                cancellationToken));
        Assert.Equal(
            [
                "Accountant:audit.entries.read",
                "Accountant:catalog.read",
                "Accountant:catalog.write",
                "Accountant:identity.employees.read",
                "Accountant:inventory.cost.read",
                "Accountant:inventory.read",
                "Accountant:inventory.settings.manage",
                "Accountant:ledger.manage",
                "Accountant:ledger.read",
                "Accountant:metadata.definitions.read",
                "Accountant:metadata.records.read",
                "Accountant:metadata.records.write",
                "Accountant:parties.read",
                "Accountant:parties.write",
                "Accountant:payments.out",
                "Accountant:payments.read",
                "Accountant:payments.refund",
                "Accountant:payments.reverse",
                "Accountant:payments.write",
                "Accountant:reporting.dashboard",
                "Accountant:reporting.export",
                "Accountant:reporting.receivables",
                "Accountant:reporting.sales",
                "Accountant:reporting.stock",
                "Accountant:sales.credit",
                "Accountant:sales.credit_price",
                "Accountant:sales.post",
                "Accountant:sales.read",
                "Accountant:sales.send",
                "Accountant:sales.write",
                "Admin:*",
                "Cashier:catalog.read",
                "Cashier:identity.employees.read",
                "Cashier:inventory.read",
                "Cashier:metadata.definitions.read",
                "Cashier:parties.add_customer",
                "Cashier:parties.read",
                "Cashier:payments.read",
                "Cashier:payments.refund",
                "Cashier:payments.write",
                "Cashier:sales.credit",
                "Cashier:sales.post",
                "Cashier:sales.read",
                "Cashier:sales.write",
                "Price editor:sales.price.edit",
                "Sales:catalog.read",
                "Sales:identity.employees.read",
                "Sales:inventory.read",
                "Sales:inventory.transfer.receive",
                "Sales:metadata.definitions.read",
                "Sales:metadata.records.read",
                "Sales:metadata.records.write",
                "Sales:parties.read",
                "Sales:parties.write",
                "Sales:payments.read",
                "Sales:payments.refund",
                "Sales:payments.write",
                "Sales:reporting.dashboard",
                "Sales:reporting.sales",
                "Sales:sales.credit",
                "Sales:sales.post",
                "Sales:sales.read",
                "Sales:sales.send",
                "Sales:sales.write",
                "Shop expenses:payments.shop_expense",
                "Shop manager:catalog.read",
                "Shop manager:identity.employees.read",
                "Shop manager:inventory.read",
                "Shop manager:inventory.transfer.receive",
                "Shop manager:metadata.definitions.read",
                "Shop manager:metadata.records.read",
                "Shop manager:metadata.records.write",
                "Shop manager:parties.read",
                "Shop manager:parties.write",
                "Shop manager:payments.read",
                "Shop manager:payments.refund",
                "Shop manager:payments.shop_expense",
                "Shop manager:payments.write",
                "Shop manager:reporting.dashboard",
                "Shop manager:reporting.sales",
                "Shop manager:sales.credit",
                "Shop manager:sales.post",
                "Shop manager:sales.read",
                "Shop manager:sales.send",
                "Shop manager:sales.write",
                "Warehouse:catalog.read",
                "Warehouse:catalog.write",
                "Warehouse:identity.employees.read",
                "Warehouse:inventory.cost.read",
                "Warehouse:inventory.read",
                "Warehouse:inventory.transfer.receive",
                "Warehouse:inventory.write",
                "Warehouse:metadata.definitions.read",
                "Warehouse:metadata.records.read",
                "Warehouse:parties.read",
                "Warehouse:sales.order_transfer",
            ],
            await TestDatabase.StringsAsync(
                app,
                "SELECT r.name || ':' || p.permission FROM identity.tenant_role_permissions p JOIN identity.tenant_roles r ON r.id = p.role_id ORDER BY 1",
                cancellationToken));
        Assert.Equal(
            ["Acme Sp. z o.o.|PL|PLN|PL1234567890"],
            await TestDatabase.StringsAsync(
                app,
                $"SELECT name || '|' || country_code || '|' || base_currency || '|' || tax_id FROM identity.tenants WHERE id = '{tenant.Value}'",
                cancellationToken));

        // Another company sees none of it.
        await using var other = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), cancellationToken);
        Assert.Equal(0, await TestDatabase.CountAsync(other, "SELECT count(*) FROM identity.tenant_roles", cancellationToken));
        Assert.Equal(0, await TestDatabase.CountAsync(other, "SELECT count(*) FROM identity.tenant_memberships", cancellationToken));
    }

    [Fact]
    public async Task Sign_up_sends_one_confirmation_link_to_the_new_user()
    {
        var email = NewEmail();

        Assert.True((await SignUpAsync(new SignUpRequest("Acme", "PL", "PLN", null, email, Password))).IsSuccess);

        var message = Assert.Single(_emails.Messages, m => m.To == email);
        Assert.Equal("Confirm your ErpCore account", message.Subject);
        Assert.Contains($"{Links.ConfirmEmail}?userId=", message.Text, StringComparison.Ordinal);
        Assert.Contains("&code=", message.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_sign_up_with_the_same_address_adds_nothing_and_emails_the_owner()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var email = NewEmail();
        Assert.True((await SignUpAsync(new SignUpRequest("Acme", "PL", "PLN", null, email, Password))).IsSuccess);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        var (tenants, users, mails) = (await CountAsync(owner, "identity.tenants"), await CountAsync(owner, "identity.\"AspNetUsers\""), _emails.Messages.Count);

        // Addresses compare case-insensitively. The code stays internal (the page shows the same answer either way), and the
        // account's owner is told that somebody tried, with the links to sign in or to reset the password.
        var second = await SignUpAsync(new SignUpRequest("Other", "DE", "EUR", null, email.ToUpperInvariant(), Password));

        Assert.Equal("identity.email_taken", second.Error?.Code);
        Assert.Equal((tenants, users), (await CountAsync(owner, "identity.tenants"), await CountAsync(owner, "identity.\"AspNetUsers\"")));
        var note = Assert.Single(_emails.Messages.Skip(mails));
        Assert.Equal(email.ToUpperInvariant(), note.To);
        Assert.Contains("already exists", note.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Account/Login", note.Text, StringComparison.Ordinal);
        Assert.Contains("Account/ForgotPassword", note.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_sign_up_page_answers_a_taken_address_like_a_new_one()
    {
        var email = NewEmail();
        Assert.True((await SignUpAsync(new SignUpRequest("Acme", "PL", "PLN", null, email, Password))).IsSuccess);

        var fresh = await PostSignUpAsync($"new-{Guid.NewGuid():N}@example.com");
        var taken = await PostSignUpAsync(email);

        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        Assert.Equal(Message(await fresh.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)), Message(await taken.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)));
    }

    /// <summary>Submits the form as a browser would, with the antiforgery token of the rendered page.</summary>
    private async Task<HttpResponseMessage> PostSignUpAsync(
        string email,
        string? vatPayer = "no",
        string country = "DE",
        string currency = "EUR",
        string? taxId = null)
    {
        using var client = _factory.CreateClient(new() { BaseAddress = new Uri("http://localhost"), HandleCookies = true });
        var page = await client.GetAsync("/Account/SignUp", TestContext.Current.CancellationToken);
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]*)\"").Groups[1].Value;

        var fields = new Dictionary<string, string>
        {
            ["CompanyName"] = "Another Co",
            ["CountryCode"] = country,
            ["BaseCurrency"] = currency,
            ["Email"] = email,
            ["Password"] = Password,
            ["__RequestVerificationToken"] = token,
        };
        if (vatPayer is not null)
        {
            fields["VatPayer"] = vatPayer;
        }

        if (taxId is not null)
        {
            fields["TaxId"] = taxId;
        }

        return await client.PostAsync("/Account/SignUp", new FormUrlEncodedContent(fields), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_form_without_an_answer_about_vat_creates_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var email = NewEmail();

        var response = await PostSignUpAsync(email, vatPayer: null);

        Assert.Equal("Answer whether the company pays VAT.", Message(await response.Content.ReadAsStringAsync(cancellationToken)));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM identity.\"AspNetUsers\" WHERE email = '{email}'", cancellationToken));
    }

    [Theory]
    [InlineData("TR", "TRY", "no", null)]
    [InlineData("GE", "GEL", "yes", "123456789")]
    [InlineData("US", "USD", "no", null)]
    public async Task A_company_of_a_country_outside_the_four_signs_up_through_the_page(string country, string currency, string vatPayer, string? taxId)
    {
        var email = NewEmail();

        var response = await PostSignUpAsync(email, vatPayer, country, currency, taxId);

        Assert.StartsWith("Check your email", Message(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)), StringComparison.Ordinal);
        Assert.Equal($"{country} {currency}", Assert.Single(await CompanyRowsAsync(await CompanyOfAsync(email), "SELECT country_code || ' ' || base_currency FROM identity.tenants WHERE id = current_setting('app.tenant_id')::uuid")));
    }

    [Fact]
    public async Task A_vat_payer_answering_yes_on_the_page_starts_with_18_percent()
    {
        var email = NewEmail();

        await PostSignUpAsync(email, "yes", "AZ", "AZN", "1234567890");

        Assert.Equal(["18 true true"], await CompanyRowsAsync(await CompanyOfAsync(email), "SELECT rate_code || ' ' || is_enabled::text || ' ' || is_default::text FROM catalog.vat_rate_settings"));
    }

    [Theory]
    [InlineData("en", "Turkey|Türkiye", "Georgia", "VAT rates are ready for Azerbaijan, Poland, Ukraine and Germany. In other countries products cannot be added yet.")]
    [InlineData("az", "Türkiyə", "Gürcüstan", "ƏDV dərəcələri Azərbaycan, Polşa, Ukrayna və Almaniya üçün hazırdır. Başqa ölkələrdə hələ məhsul əlavə etmək olmur.")]
    public async Task The_page_offers_every_country_and_currency_the_usual_ones_first(string language, string turkey, string georgia, string countryNote)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("Accept-Language", language);

        var html = await client.GetStringAsync("/Account/SignUp", TestContext.Current.CancellationToken);

        Assert.Contains($"id=\"country-hint\">{countryNote}</p>", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        var countries = Options(html, "CountryCode");
        Assert.Equal(249, countries.Count);
        Assert.Equal(249, countries.Select(c => c.Code).Distinct().Count());
        Assert.Equal(["AZ", "PL", "UA", "DE"], countries.Take(4).Select(c => c.Code));
        Assert.All(countries, c => Assert.NotEqual(c.Code, c.Label));
        var byName = StringComparer.Create(CultureInfo.GetCultureInfo(language), ignoreCase: false);
        Assert.Equal(countries.Skip(4).Select(c => c.Label).Order(byName), countries.Skip(4).Select(c => c.Label));
        Assert.Contains(countries.Single(c => c.Code == "TR").Label, turkey.Split('|'));
        Assert.Equal(georgia, countries.Single(c => c.Code == "GE").Label);

        var currencies = Options(html, "BaseCurrency");
        Assert.Equal(155, currencies.Count);
        Assert.Equal(["AZN", "PLN", "UAH", "EUR", "USD"], currencies.Take(5).Select(c => c.Code));
        Assert.Equal(currencies.Skip(5).Select(c => c.Code).Order(StringComparer.Ordinal), currencies.Skip(5).Select(c => c.Code));
        Assert.All(currencies, c => Assert.StartsWith($"{c.Code} — ", c.Label, StringComparison.Ordinal));
    }

    /// <summary>For some countries the runtime's plain "az" names are in another script, or in English (ERPCO-789).</summary>
    [Fact]
    public async Task The_azerbaijani_page_names_countries_and_currencies_in_latin_azerbaijani()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("Accept-Language", "az");

        var html = await client.GetStringAsync("/Account/SignUp", TestContext.Current.CancellationToken);

        var countries = Options(html, "CountryCode");
        var currencies = Options(html, "BaseCurrency");
        string Country(string code) => countries.Single(c => c.Code == code).Label;
        string Currency(string code) => currencies.Single(c => c.Code == code).Label;
        Assert.Equal("İraq", Country("IQ"));
        Assert.Equal("İran", Country("IR"));
        Assert.Equal("Rusiya", Country("RU"));
        Assert.Equal("IQD — İraq Dinarı", Currency("IQD"));
        Assert.Equal("IRR — İran Rialı", Currency("IRR"));
        Assert.Equal("RUB — Rusiya Rublu", Currency("RUB"));
        Assert.All(countries.Concat(currencies), c => Assert.DoesNotMatch(@"[\p{IsCyrillic}\p{IsArabic}]", c.Label));
    }

    private static List<(string Code, string Label)> Options(string html, string field)
    {
        var list = Regex.Match(html, $"<select[^>]*name=\"{field}\".*?</select>", RegexOptions.Singleline).Value;
        return [.. Regex.Matches(list, "<option value=\"([A-Z]+)\"[^>]*>([^<]*)</option>")
            .Select(option => (option.Groups[1].Value, WebUtility.HtmlDecode(option.Groups[2].Value)))];
    }

    private async Task<TenantId> CompanyOfAsync(string email)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        var id = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT m.tenant_id::text FROM identity.tenant_memberships m JOIN identity.\"AspNetUsers\" u ON u.id = m.user_id WHERE u.email = '{email}'",
            cancellationToken));
        return new TenantId(Guid.Parse(id));
    }

    [Fact]
    public async Task A_company_that_does_not_pay_vat_starts_as_a_non_payer_from_the_beginning()
    {
        var result = await SignUpAsync(new SignUpRequest("Acme", "AZ", "AZN", null, NewEmail(), Password, IsVatPayer: false));
        Assert.True(result.IsSuccess, result.Error?.Message);

        Assert.Equal(["false 2000-01-01"], await CompanyRowsAsync(result.Value, "SELECT is_vat_payer::text || ' ' || effective_from::text FROM sales.vat_statuses"));
        Assert.Empty(await CompanyRowsAsync(result.Value, "SELECT rate_code FROM catalog.vat_rate_settings"));
        Assert.Single(await CompanyRowsAsync(result.Value, "SELECT action FROM audit.entries WHERE entity_type = 'VatStatus'"));
    }

    [Fact]
    public async Task No_company_is_left_when_its_not_a_vat_payer_answer_cannot_be_written()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        _ = _factory.Services;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        var (tenants, users) = (await CountAsync(owner, "identity.tenants"), await CountAsync(owner, "identity.\"AspNetUsers\""));
        var request = new SignUpRequest("Acme", "AZ", "AZN", null, NewEmail(), Password, IsVatPayer: false);

        await TestDatabase.ExecuteAsync(owner, """
            CREATE FUNCTION sales.refuse_vat_status() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused by the test'; END $$;
            CREATE TRIGGER refuse_vat_status BEFORE INSERT ON sales.vat_statuses FOR EACH ROW EXECUTE FUNCTION sales.refuse_vat_status();
            """, cancellationToken);
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => SignUpAsync(request));
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, "DROP TRIGGER refuse_vat_status ON sales.vat_statuses; DROP FUNCTION sales.refuse_vat_status();", cancellationToken);
        }

        Assert.Equal((tenants, users), (await CountAsync(owner, "identity.tenants"), await CountAsync(owner, "identity.\"AspNetUsers\"")));

        // Nothing kept the address, so the person can sign up again, and the answer is written this time.
        var again = await SignUpAsync(request);
        Assert.True(again.IsSuccess, again.Error?.Message);
        Assert.Equal(["false"], await CompanyRowsAsync(again.Value, "SELECT is_vat_payer::text FROM sales.vat_statuses"));
    }

    [Fact]
    public async Task An_azerbaijani_vat_payer_starts_with_18_percent_as_the_default_rate()
    {
        var result = await SignUpAsync(new SignUpRequest("Acme", "AZ", "AZN", "1234567890", NewEmail(), Password, IsVatPayer: true));
        Assert.True(result.IsSuccess, result.Error?.Message);

        Assert.Equal(["18 true true"], await CompanyRowsAsync(result.Value, "SELECT rate_code || ' ' || is_enabled::text || ' ' || is_default::text FROM catalog.vat_rate_settings"));
        Assert.Empty(await CompanyRowsAsync(result.Value, "SELECT is_vat_payer::text FROM sales.vat_statuses"));
    }

    [Theory]
    [InlineData(null, "identity.tax_id_required")]
    [InlineData("  ", "identity.tax_id_required")]
    [InlineData("123456789012345678901", "identity.invalid_tax_id")]
    public async Task A_vat_payer_without_a_usable_tax_id_is_refused(string? taxId, string expectedCode)
    {
        var result = await SignUpAsync(new SignUpRequest("Acme", "AZ", "AZN", taxId, NewEmail(), Password, IsVatPayer: true));

        Assert.Equal(expectedCode, result.Error?.Code);
    }

    private async Task<List<string>> CompanyRowsAsync(TenantId company, string sql)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, company, cancellationToken);
        return [.. await TestDatabase.StringsAsync(app, sql, cancellationToken)];
    }

    private static string Message(string html) =>
        Regex.Match(html, "role=\"alert\">([^<]*)").Groups[1].Value;

    [Theory]
    [InlineData("", "PL", "PLN", "short-password-is-fine-here-1A!", "identity.invalid_company_name")]
    [InlineData("Acme", "POL", "PLN", "short-password-is-fine-here-1A!", "identity.invalid_country")]
    [InlineData("Acme", "P1", "PLN", "short-password-is-fine-here-1A!", "identity.invalid_country")]
    [InlineData("Acme", "PL", "zl", "short-password-is-fine-here-1A!", "identity.invalid_currency")]
    [InlineData("Acme", "PL", "PLN", "tooshort", "identity.invalid_password")]
    public async Task Invalid_data_is_refused_and_nothing_is_written(string company, string country, string currency, string password, string expectedCode)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        var (tenants, users) = (await CountAsync(owner, "identity.tenants"), await CountAsync(owner, "identity.\"AspNetUsers\""));

        var result = await SignUpAsync(new SignUpRequest(company, country, currency, null, NewEmail(), password));

        Assert.Equal(expectedCode, result.Error?.Code);
        Assert.Equal((tenants, users), (await CountAsync(owner, "identity.tenants"), await CountAsync(owner, "identity.\"AspNetUsers\"")));
    }

    private static string NewEmail() => $"owner-{Guid.NewGuid():N}@example.com";

    private static Task<long> CountAsync(Npgsql.NpgsqlConnection owner, string table) =>
        TestDatabase.CountAsync(owner, $"SELECT count(*) FROM {table}", TestContext.Current.CancellationToken);

    private async Task<Result<TenantId>> SignUpAsync(SignUpRequest request)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAccountService>()
            .SignUpAsync(request, Links, TestContext.Current.CancellationToken);
    }
}
