using ErpCore.Infrastructure.Email;
using System.Net;
using System.Text.RegularExpressions;
using ErpCore.IntegrationTests.Api;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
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
    public async Task Sign_up_creates_the_company_its_first_admin_and_the_starter_roles()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var email = NewEmail();

        var result = await SignUpAsync(new SignUpRequest("Acme Sp. z o.o.", "PL", "PLN", "PL1234567890", email, Password));

        Assert.True(result.IsSuccess, result.Error?.Message);
        var tenant = result.Value;

        // Read back the way the application reads it: as the runtime role, with the new tenant set.
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, cancellationToken);
        Assert.Equal(["Accountant", "Admin", "Sales", "Shop manager", "Warehouse"], await TestDatabase.StringsAsync(app, "SELECT name FROM identity.tenant_roles ORDER BY name", cancellationToken));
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
    private async Task<HttpResponseMessage> PostSignUpAsync(string email)
    {
        using var client = _factory.CreateClient(new() { BaseAddress = new Uri("http://localhost"), HandleCookies = true });
        var page = await client.GetAsync("/Account/SignUp", TestContext.Current.CancellationToken);
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]*)\"").Groups[1].Value;

        return await client.PostAsync("/Account/SignUp", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["CompanyName"] = "Another Co",
            ["CountryCode"] = "DE",
            ["BaseCurrency"] = "EUR",
            ["Email"] = email,
            ["Password"] = Password,
            ["__RequestVerificationToken"] = token,
        }), TestContext.Current.CancellationToken);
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
