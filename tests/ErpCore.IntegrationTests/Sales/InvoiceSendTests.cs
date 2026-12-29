using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Sending a posted document: the buyer's snapshot address and only it, both confirmations, the PDF attachment, and the three caps
/// (per invoice per day, per company per hour, instance-wide per day). Each successful send leaves exactly one delivery row.
/// </summary>
public sealed class InvoiceSendTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string BuyerEmail = "buyer@acme.example";

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "invoice-send");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_send_needs_no_recipient_and_attaches_the_stored_pdf()
    {
        var invoice = await PostedInvoiceAsync(BuyerEmail);

        var sent = await PostJsonAsync(_sales.Client, $"/api/sales/invoices/{invoice}/send", new { });

        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        var message = Assert.Single(_sales.Handler.Emails.Messages, mail => mail.To == BuyerEmail);
        var attachment = Assert.Single(message.Attachments!);
        Assert.Equal("application/pdf", attachment.ContentType);
        Assert.Equal("FV-2026-0001.pdf", attachment.FileName);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(attachment.Content.Span[..4]));
        Assert.Equal(1, await DeliveryCountAsync(invoice));
        Assert.Equal("sent", await DeliveryStatusAsync(invoice));
    }

    [Fact]
    public async Task A_request_that_names_a_recipient_is_refused()
    {
        var invoice = await PostedInvoiceAsync(BuyerEmail);

        var refused = await PostJsonAsync(_sales.Client, $"/api/sales/invoices/{invoice}/send", new { to = "attacker@example.com" });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.recipient_override_forbidden", problem.GetProperty("code").GetString());
        Assert.DoesNotContain(_sales.Handler.Emails.Messages, mail => mail.To == "attacker@example.com");
        Assert.Equal(0, await DeliveryCountAsync(invoice));
    }

    [Fact]
    public async Task A_recipient_named_with_another_casing_is_still_refused()
    {
        var invoice = await PostedInvoiceAsync(BuyerEmail);

        var refused = await PostJsonAsync(_sales.Client, $"/api/sales/invoices/{invoice}/send", new { To = "attacker@example.com" });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("sales.recipient_override_forbidden", await CodeOfAsync(refused));
        Assert.Equal(0, await DeliveryCountAsync(invoice));
    }

    [Fact]
    public async Task An_invoice_without_a_buyer_email_is_refused()
    {
        var invoice = await PostedInvoiceAsync(buyerEmail: null);

        var refused = await PostJsonAsync(_sales.Client, $"/api/sales/invoices/{invoice}/send", new { });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.recipient_missing", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task An_unconfirmed_sender_is_refused()
    {
        var invoice = await PostedInvoiceAsync(BuyerEmail);
        await SetConfirmedAsync(await OwnerUserIdAsync(), confirmed: false);

        var refused = await PostJsonAsync(_sales.Client, $"/api/sales/invoices/{invoice}/send", new { });

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.sender_unconfirmed", problem.GetProperty("code").GetString());
        Assert.Equal(0, await DeliveryCountAsync(invoice));
    }

    [Fact]
    public async Task An_unconfirmed_owner_is_refused_even_when_the_sender_is_confirmed()
    {
        var invoice = await PostedInvoiceAsync(BuyerEmail);
        var member = await SalesMemberAsync();
        await SetConfirmedAsync(await OwnerUserIdAsync(), confirmed: false);

        var refused = await PostJsonAsync(member, $"/api/sales/invoices/{invoice}/send", new { });

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.owner_unconfirmed", problem.GetProperty("code").GetString());
        Assert.Equal(0, await DeliveryCountAsync(invoice));
    }

    [Fact]
    public async Task A_worker_without_email_sends_only_while_the_owner_is_confirmed()
    {
        var invoice = await PostedInvoiceAsync(BuyerEmail);
        var worker = await WorkerSignInTests.CreateAsync(_sales.Client, "seller");
        var browser = _sales.Handler.NewBrowser();
        await WorkerSignInTests.SetOwnPasswordAsync(browser, worker);
        await BffHarness.LoginAsync(browser, worker.SignInName, WorkerSignInTests.Own);
        var owner = await OwnerUserIdAsync();
        await SetConfirmedAsync(owner, confirmed: false);

        var refused = await PostJsonAsync(browser, $"/api/sales/invoices/{invoice}/send", new { });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("sales.owner_unconfirmed", await CodeOfAsync(refused));

        await SetConfirmedAsync(owner, confirmed: true);
        var sent = await PostJsonAsync(browser, $"/api/sales/invoices/{invoice}/send", new { });
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        Assert.Equal(1, await DeliveryCountAsync(invoice));
    }

    [Fact]
    public async Task A_member_without_sales_send_is_forbidden()
    {
        var invoice = await PostedInvoiceAsync(BuyerEmail);
        var invited = $"warehouse-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _sales.Handler.InviteAsync(invited, ["Warehouse"])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(invited);
        var member = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(member, invited);

        var refused = await PostJsonAsync(member, $"/api/sales/invoices/{invoice}/send", new { });

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(0, await DeliveryCountAsync(invoice));
    }

    [Fact]
    public async Task A_fourth_send_of_one_invoice_in_a_day_is_refused()
    {
        var invoice = await PostedInvoiceAsync(BuyerEmail);
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await PostJsonAsync(_sales.Client, $"/api/sales/invoices/{invoice}/send", new { })).StatusCode);
        }

        var refused = await PostJsonAsync(_sales.Client, $"/api/sales/invoices/{invoice}/send", new { });

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.send_rate_limited", problem.GetProperty("code").GetString());
        Assert.Equal(3, await DeliveryCountAsync(invoice));
    }

    [Fact]
    public async Task The_twenty_first_send_of_a_company_in_an_hour_is_refused()
    {
        var invoices = await PostedInvoicesAsync(7);
        foreach (var invoice in invoices.Take(6))
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                var sent = await PostJsonAsync(_sales.Client, $"/api/sales/invoices/{invoice}/send", new { });
                Assert.True(sent.StatusCode == HttpStatusCode.Accepted, $"send {attempt} of {invoice} answered {(int) sent.StatusCode}");
            }
        }

        // Twenty sends went out: eighteen above and two of the seventh invoice. The twenty-first is the refusal.
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await PostJsonAsync(_sales.Client, $"/api/sales/invoices/{invoices[6]}/send", new { })).StatusCode);
        }

        var refused = await PostJsonAsync(_sales.Client, $"/api/sales/invoices/{invoices[6]}/send", new { });

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("sales.send_rate_limited", await CodeOfAsync(refused));
        Assert.Equal(2, await DeliveryCountAsync(invoices[6]));
    }

    [Fact]
    public async Task The_instance_daily_cap_counts_every_company()
    {
        // The cap counts the whole database, so the test starts from a known zero and gives this company a low cap. The two rows
        // another company recorded today are invisible to the app role's row-level security; only the instance count sees them.
        await DeleteDeliveriesAsync();
        await using var capped = new SalesHarness(
            postgres,
            "cap",
            new Dictionary<string, string?> { ["Sales__Send__GlobalDailyCap"] = "3" });
        await capped.InitializeAsync();
        await SeedDeliveriesAsync(Guid.CreateVersion7(), count: 2);

        var invoices = await PostedInvoicesAsync(capped, 2);
        Assert.Equal(
            HttpStatusCode.Accepted,
            (await PostJsonAsync(capped.Client, $"/api/sales/invoices/{invoices[0]}/send", new { })).StatusCode);

        var refused = await PostJsonAsync(capped.Client, $"/api/sales/invoices/{invoices[1]}/send", new { });

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("sales.send_rate_limited", await CodeOfAsync(refused));
    }

    private async Task<Guid> PostedInvoiceAsync(string? buyerEmail) => (await PostedInvoicesAsync(1, buyerEmail))[0];

    private Task<List<Guid>> PostedInvoicesAsync(int count, string? buyerEmail = BuyerEmail) =>
        PostedInvoicesAsync(_sales, count, buyerEmail);

    private static async Task<List<Guid>> PostedInvoicesAsync(SalesHarness sales, int count, string? buyerEmail = BuyerEmail)
    {
        var warehouse = await sales.CreateWarehouseAsync();
        var customer = await sales.CreateCustomerAsync(email: buyerEmail);
        var product = await sales.CreateProductAsync();
        await sales.ReceiveAsync(warehouse, product, count * 2m, 10.00m);

        var invoices = new List<Guid>();
        for (var index = 0; index < count; index++)
        {
            var invoice = await sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
            Assert.Equal(HttpStatusCode.OK, (await sales.PostAsync(invoice)).StatusCode);
            invoices.Add(invoice);
        }

        return invoices;
    }

    /// <summary>An invited member with the Sales role: confirmed, holds <c>sales.send</c>, and is not the company's owner.</summary>
    private async Task<HttpClient> SalesMemberAsync()
    {
        var invited = $"sender-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _sales.Handler.InviteAsync(invited, ["Sales"])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(invited);
        var member = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(member, invited);
        return member;
    }

    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string path, object body) =>
        BffHarness.PostJsonAsync(client, path, body);

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("code").GetString();

    private async Task<string> DeliveryStatusAsync(Guid invoice)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT status FROM sales.invoice_deliveries WHERE tenant_id = @tenant AND invoice_id = @invoice",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("invoice", invoice);
        return (string) (await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task<int> DeliveryCountAsync(Guid invoice)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM sales.invoice_deliveries WHERE tenant_id = @tenant AND invoice_id = @invoice",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("invoice", invoice);
        return Convert.ToInt32(await command.ExecuteScalarAsync(Ct), CultureInfo.InvariantCulture);
    }

    private async Task SeedDeliveriesAsync(Guid tenant, int count)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        for (var index = 0; index < count; index++)
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO sales.invoice_deliveries (id, tenant_id, invoice_id, recipient, sent_by, sent_at, status, provider_message_id)
                VALUES (@id, @tenant, @invoice, @recipient, NULL, now(), 'sent', NULL)
                """,
                owner);
            command.Parameters.AddWithValue("id", Guid.CreateVersion7());
            command.Parameters.AddWithValue("tenant", tenant);
            command.Parameters.AddWithValue("invoice", Guid.CreateVersion7());
            command.Parameters.AddWithValue("recipient", "other@example.com");
            await command.ExecuteNonQueryAsync(Ct);
        }
    }

    private async Task DeleteDeliveriesAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand("DELETE FROM sales.invoice_deliveries", owner);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>The sign-up founder: the one active membership this company created itself.</summary>
    private async Task<Guid> OwnerUserIdAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT user_id FROM identity.tenant_memberships WHERE tenant_id = @tenant AND invited_by_user_id IS NULL",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        return (Guid) (await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task SetConfirmedAsync(Guid userId, bool confirmed)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "UPDATE identity.\"AspNetUsers\" SET email_confirmed = @confirmed WHERE id = @id",
            owner);
        command.Parameters.AddWithValue("confirmed", confirmed);
        command.Parameters.AddWithValue("id", userId);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
