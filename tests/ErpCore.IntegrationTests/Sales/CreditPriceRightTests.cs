using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.IntegrationTests.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Lowering a price on a posted invoice with no goods back needs <c>sales.credit_price</c> besides <c>sales.credit</c>, on create and
/// on post. A return of goods needs <c>sales.credit</c> only.
/// </summary>
public sealed class CreditPriceRightTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "credit-price");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_member_without_the_right_still_credits_returned_goods()
    {
        var (invoice, line) = await PostedInvoiceAsync();
        var member = await MemberWithoutTheRightAsync();

        var created = await BffHarness.PostJsonAsync(member, Path(invoice), Return(line));
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));

        var posted = await PostAsync(member, await IdOf(created));
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_member_without_the_right_creates_no_price_credit_note()
    {
        var (invoice, line) = await PostedInvoiceAsync();
        var member = await MemberWithoutTheRightAsync();

        var unpriced = await BffHarness.PostJsonAsync(member, $"{Path(invoice)}/preview", Price(line));
        Assert.Equal(HttpStatusCode.Forbidden, unpriced.StatusCode);
        Assert.Equal("sales.credit_price_required", await SalesHarness.CodeOf(unpriced));

        var refused = await BffHarness.PostJsonAsync(member, Path(invoice), Price(line));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("sales.credit_price_required", await SalesHarness.CodeOf(refused));

        var notes = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices?correctsInvoiceId={invoice}", Ct);
        Assert.Equal(0, notes.GetArrayLength());
    }

    [Fact]
    public async Task A_member_without_the_right_posts_no_price_credit_note_somebody_else_drafted()
    {
        var (invoice, line) = await PostedInvoiceAsync();
        var drafted = await _sales.PostJsonAsync(Path(invoice), Price(line));
        Assert.Equal(HttpStatusCode.Created, drafted.StatusCode);
        var note = await IdOf(drafted);
        var member = await MemberWithoutTheRightAsync();

        var refused = await PostAsync(member, note);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("sales.credit_price_required", await SalesHarness.CodeOf(refused));

        var shown = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{note}", Ct);
        Assert.Equal("draft", shown.GetProperty("status").GetString());
    }

    [Fact]
    public async Task An_accountant_creates_and_posts_a_price_credit_note()
    {
        var (invoice, line) = await PostedInvoiceAsync();
        var accountant = await MemberAsync("Accountant");

        var created = await BffHarness.PostJsonAsync(accountant.Browser, Path(invoice), Price(line));
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));

        var posted = await PostAsync(accountant.Browser, await IdOf(created));
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_member_without_sales_credit_posts_no_return_note_somebody_else_drafted()
    {
        var (invoice, line) = await PostedInvoiceAsync();
        var drafted = await _sales.PostJsonAsync(Path(invoice), Return(line));
        Assert.Equal(HttpStatusCode.Created, drafted.StatusCode);
        var note = await IdOf(drafted);

        // Every right but sales.credit, sales.post among them. No starter role is made so; a role made by hand can be.
        var (member, email) = await MemberAsync("Sales");
        var every = _sales.Handler.Factory.Services.GetRequiredService<PermissionSet>().All;
        await LocationScopeSetup.GrantAsync(
            _sales.Handler, _sales.Client, email, [.. every.Where(permission => permission != "sales.credit")]);

        var refused = await PostAsync(member, note);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("sales.credit_required", await SalesHarness.CodeOf(refused));

        var shown = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{note}", Ct);
        Assert.Equal("draft", shown.GetProperty("status").GetString());
    }

    private static string Path(Guid invoice) => $"/api/sales/invoices/{invoice}/credit-notes";

    private static object Return(Guid line) =>
        new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } };

    private static object Price(Guid line) =>
        new { issueDate = "2026-11-28", kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "15.00" } } };

    private static Task<HttpResponseMessage> PostAsync(HttpClient browser, Guid document) =>
        BffHarness.PostJsonAsync(browser, $"/api/sales/invoices/{document}/post", new { });

    private static async Task<Guid> IdOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

    private async Task<(Guid Invoice, Guid Line)> PostedInvoiceAsync()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 3m, 10.00m);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var posted = await _sales.PostAndReadAsync(invoice);
        return (invoice, posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid());
    }

    private async Task<(HttpClient Browser, string Email)> MemberAsync(string role)
    {
        var email = $"price-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _sales.Handler.InviteAsync(email, [role])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(email);
        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return (browser, email);
    }

    /// <summary>A Sales member who also holds a company role with <c>sales.credit</c> alone; there is no route that creates a role.</summary>
    private async Task<HttpClient> MemberWithoutTheRightAsync()
    {
        var (browser, email) = await MemberAsync("Sales");
        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            var tenant = $"SELECT tenant_id FROM identity.tenant_memberships WHERE user_id = (SELECT id FROM identity.\"AspNetUsers\" WHERE email = '{email}')";
            await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', ({tenant})::text, false)", Ct);
            await TestDatabase.ExecuteAsync(owner, $"INSERT INTO identity.tenant_roles (id, tenant_id, name) SELECT gen_random_uuid(), ({tenant}), '{role}'", Ct);
            Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, 'sales.credit', tenant_id FROM identity.tenant_roles WHERE name = '{role}'", Ct));
        }

        var members = await _sales.Client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        var membership = members.EnumerateArray().Single(m => m.GetProperty("email").GetString() == email)
            .GetProperty("membershipId").GetGuid();
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _sales.PutJsonAsync($"/api/identity/members/{membership}/roles", new { roles = new[] { "Sales", role } })).StatusCode);
        return browser;
    }
}
