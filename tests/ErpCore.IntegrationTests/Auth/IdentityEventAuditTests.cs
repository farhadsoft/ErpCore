using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The security events a command writes inside its own transaction: an invitation sent, accepted or revoked, and a company
/// profile or logo change. One row per event with the actor, the company and the raw network fields, never a secret; the change and its
/// event commit or roll back together; the company reads its own rows through the API, another company reads none of them, and global
/// rows never appear. A company's own entity rows stay in the company trail, not the global one (Tenant.Id is a TenantId).
/// </summary>
public sealed class IdentityEventAuditTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private static readonly IPAddress ClientAddress = IPAddress.Parse("198.51.100.77");

    // A real 1×1 PNG: the signature is what the sanitizer walks; the pixels are never decoded.
    private const string OnePixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(
            postgres,
            new Dictionary<string, string?> { ["Identity__Invitations__RecipientCooldownMinutes"] = "1" },
            configureServices: services =>
            services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(ClientAddress)));
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task An_invitation_sent_is_recorded_under_the_company_with_the_admin_actor()
    {
        var (tenant, admin, adminId, browser) = await OpenCompanyAsync("sent");
        var marker = MarkClient(browser);
        var invited = NewEmail("invited");

        var membershipId = await InviteMemberAsync(browser, invited);

        var row = Assert.Single(await EventRowsAsync("identity.invitation", membershipId.ToString()), r => r.Action == "sent");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(adminId, row.UserId);
        Assert.Equal(membershipId.ToString(), FieldOf(row, "membershipId"));
        AssertClean(row, ["membershipId", "ip", "userAgent"], marker, invited, admin, BffHarness.Password);

        // The link's nonce is a secret: the event carries the membership id, never the nonce.
        var nonce = await ScalarAsync($"SELECT encode(invitation_nonce, 'hex') FROM identity.tenant_memberships WHERE id = '{membershipId}'");
        Assert.NotNull(nonce);
        Assert.DoesNotContain(nonce!, row.Changes, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_resend_writes_another_sent_row_under_the_same_company()
    {
        var (tenant, _, adminId, browser) = await OpenCompanyAsync("resend");
        MarkClient(browser);
        var invited = NewEmail("invited");
        var membershipId = await InviteMemberAsync(browser, invited);

        // Past the one-minute gap between two emails to the same address (ERPCO-310).
        _harness.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await BffHarness.PostJsonAsync(browser, $"/api/identity/members/{membershipId}/invitation/resend", new { })).StatusCode);

        var rows = (await EventRowsAsync("identity.invitation", membershipId.ToString())).Where(r => r.Action == "sent").ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(tenant.Value, row.TenantId);
            Assert.Equal(adminId, row.UserId);
        });
    }

    [Fact]
    public async Task An_invitation_accepted_through_the_link_is_recorded_with_the_invited_user_as_actor()
    {
        var (tenant, admin, _, browser) = await OpenCompanyAsync("accept-link");
        var invited = NewEmail("invited");
        var membershipId = await InviteMemberAsync(browser, invited);
        var link = _harness.InvitationLinkFor(invited);
        var invitedId = await UserIdAsync(invited);

        var member = _harness.NewBrowser();
        var marker = MarkClient(member);
        await _harness.AcceptInvitationAsync(member, invited);

        var row = Assert.Single(await EventRowsAsync("identity.invitation", membershipId.ToString()), r => r.Action == "accepted");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(invitedId, row.UserId);
        AssertClean(row, ["membershipId", "ip", "userAgent"], marker, invited, admin, BffHarness.Password, link.Code);
    }

    [Fact]
    public async Task An_invitation_accepted_on_the_invitations_page_is_recorded_with_the_invited_user_as_actor()
    {
        var (tenant, _, _, browser) = await OpenCompanyAsync("accept-page");
        // A user who already has a password (their own company) accepts on the invitations page, in their own session.
        var existing = NewEmail("existing");
        await _harness.SignUpAsync(existing, "Other");
        await _harness.ConfirmAsync(existing);
        var existingId = await UserIdAsync(existing);
        var membershipId = await InviteMemberAsync(browser, existing);

        var member = _harness.NewBrowser();
        var marker = MarkClient(member);
        await BffHarness.LoginAsync(member, existing);
        var page = await member.GetAsync("/Account/Invitations", Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(Ct);
        var accepted = await member.PostAsync("/Account/Invitations", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["invitationId"] = BffHarness.HiddenValue(html, "invitationId"),
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), Ct);
        Assert.Contains("The invitation is accepted", await accepted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var row = Assert.Single(await EventRowsAsync("identity.invitation", membershipId.ToString()), r => r.Action == "accepted");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(existingId, row.UserId);
        AssertClean(row, ["membershipId", "ip", "userAgent"], marker, existing, BffHarness.Password);
    }

    [Fact]
    public async Task A_revoked_invitation_is_recorded_with_the_admin_actor()
    {
        var (tenant, admin, adminId, browser) = await OpenCompanyAsync("revoke");
        var marker = MarkClient(browser);
        var invited = NewEmail("invited");
        var membershipId = await InviteMemberAsync(browser, invited);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await BffHarness.PostJsonAsync(browser, $"/api/identity/members/{membershipId}/invitation/revoke", new { })).StatusCode);

        var row = Assert.Single(await EventRowsAsync("identity.invitation", membershipId.ToString()), r => r.Action == "revoked");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(adminId, row.UserId);
        AssertClean(row, ["membershipId", "ip", "userAgent"], marker, invited, admin, BffHarness.Password);
    }

    [Fact]
    public async Task A_profile_update_is_recorded_under_the_company_without_the_values_it_changed()
    {
        var (tenant, _, adminId, browser) = await OpenCompanyAsync("profile");
        var marker = MarkClient(browser);

        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.PutJsonAsync(browser, "/api/identity/company", new
        {
            name = "Seller Sp. z o.o.",
            taxId = "1111111111",
            addressLine1 = "ul. Prosta 1",
            city = "Warszawa",
            email = "billing@seller.example",
            phone = "+48 22 000 00 00",
        })).StatusCode);

        var row = Assert.Single(await EventRowsAsync("identity.company", tenant.Value.ToString()), r => r.Action == "profile_updated");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(adminId, row.UserId);
        Assert.Equal(tenant.Value.ToString(), FieldOf(row, "companyId"));
        AssertClean(row, ["companyId", "ip", "userAgent"], marker, "1111111111", "ul. Prosta 1", "billing@seller.example", "+48 22 000 00 00");
    }

    [Fact]
    public async Task A_logo_update_is_recorded_under_the_company()
    {
        var (tenant, _, adminId, browser) = await OpenCompanyAsync("logo");
        var marker = MarkClient(browser);

        Assert.Equal(HttpStatusCode.NoContent, (await PutLogoAsync(browser, Convert.FromBase64String(OnePixelPng), "logo.png", "image/png")).StatusCode);

        var row = Assert.Single(await EventRowsAsync("identity.company", tenant.Value.ToString()), r => r.Action == "logo_updated");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(adminId, row.UserId);
        AssertClean(row, ["companyId", "ip", "userAgent"], marker);
    }

    [Fact]
    public async Task The_company_entity_rows_stay_in_the_company_trail_not_the_global_one()
    {
        var (tenant, _, _, browser) = await OpenCompanyAsync("entity");
        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.PutJsonAsync(browser, "/api/identity/company", new { name = "Renamed" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutLogoAsync(browser, Convert.FromBase64String(OnePixelPng), "logo.png", "image/png")).StatusCode);

        // Tenant.Id is a TenantId, so the capture attributes the company's own rows to it: they land in entries under the company,
        // never in global_entries (the stale "global → invisible" claim).
        var companyId = tenant.Value.ToString();
        Assert.True(await CountAsync($"SELECT count(*) FROM audit.entries WHERE entity_type = 'Tenant' AND entity_id = '{companyId}' AND tenant_id = '{companyId}' AND action = 'Updated'") >= 2);
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM audit.global_entries WHERE entity_type = 'Tenant' AND entity_id = '{companyId}'"));

        var entries = (await browser.GetFromJsonAsync<JsonElement>($"/api/audit/entries?entityType=Tenant&entityId={companyId}", Ct)).GetProperty("items");
        Assert.Contains(entries.EnumerateArray(), e => e.GetProperty("action").GetString() == "Updated");
    }

    [Fact]
    public async Task The_company_reads_its_own_events_another_company_reads_none_and_global_rows_never_appear()
    {
        var (tenantA, _, _, browserA) = await OpenCompanyAsync("vis-a");
        MarkClient(browserA);
        var invited = NewEmail("vis-invited");
        await InviteMemberAsync(browserA, invited);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), invited);
        var revokedId = await InviteMemberAsync(browserA, NewEmail("vis-revoked"));
        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.PostJsonAsync(browserA, $"/api/identity/members/{revokedId}/invitation/revoke", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.PutJsonAsync(browserA, "/api/identity/company", new { name = "Vis Co" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutLogoAsync(browserA, Convert.FromBase64String(OnePixelPng), "logo.png", "image/png")).StatusCode);

        var (_, _, _, browserB) = await OpenCompanyAsync("vis-b");

        var invitationsA = (await browserA.GetFromJsonAsync<JsonElement>("/api/audit/entries?entityType=identity.invitation", Ct)).GetProperty("items");
        Assert.Contains(invitationsA.EnumerateArray(), e => e.GetProperty("action").GetString() == "sent");
        Assert.Contains(invitationsA.EnumerateArray(), e => e.GetProperty("action").GetString() == "accepted");
        Assert.Contains(invitationsA.EnumerateArray(), e => e.GetProperty("action").GetString() == "revoked");
        var companyA = (await browserA.GetFromJsonAsync<JsonElement>("/api/audit/entries?entityType=identity.company", Ct)).GetProperty("items");
        Assert.Contains(companyA.EnumerateArray(), e => e.GetProperty("action").GetString() == "profile_updated");
        Assert.Contains(companyA.EnumerateArray(), e => e.GetProperty("action").GetString() == "logo_updated");

        // RLS is the only tenant filter: the other company's trail holds none of these rows.
        Assert.Empty((await browserB.GetFromJsonAsync<JsonElement>("/api/audit/entries?entityType=identity.invitation", Ct)).GetProperty("items").EnumerateArray());
        Assert.Empty((await browserB.GetFromJsonAsync<JsonElement>("/api/audit/entries?entityType=identity.company", Ct)).GetProperty("items").EnumerateArray());

        // Global rows exist (the sign-ups wrote AppUser rows) but the company trail never returns them.
        Assert.True(await CountAsync("SELECT count(*) FROM audit.global_entries WHERE entity_type = 'AppUser'") > 0);
        Assert.Empty((await browserA.GetFromJsonAsync<JsonElement>("/api/audit/entries?entityType=AppUser", Ct)).GetProperty("items").EnumerateArray());
        Assert.Empty((await browserA.GetFromJsonAsync<JsonElement>("/api/audit/entries?entityType=identity.account", Ct)).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task A_failed_invitation_event_rolls_the_acceptance_back()
    {
        var (_, _, _, browser) = await OpenCompanyAsync("atomic-accept");
        var invited = NewEmail("invited");
        var membershipId = await InviteMemberAsync(browser, invited);
        var link = _harness.InvitationLinkFor(invited);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await InstallEventFailureAsync(owner, "identity.invitation");
        HttpResponseMessage accepted;
        try
        {
            accepted = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), link, "An0ther!Passw0rd#");
        }
        finally
        {
            await DropEventFailureAsync(owner);
        }

        Assert.Equal(HttpStatusCode.InternalServerError, accepted.StatusCode);
        Assert.Equal(["Invited"], await TestDatabase.StringsAsync(owner, $"SELECT status FROM identity.tenant_memberships WHERE id = '{membershipId}'", Ct));
        Assert.Equal(["|false"], await TestDatabase.StringsAsync(owner, $"SELECT coalesce(password_hash, '') || '|' || email_confirmed FROM identity.\"AspNetUsers\" WHERE email = '{invited}'", Ct));
        // The whole transaction rolled back: neither the event row nor the accept's membership update survived (the invite's own
        // Created row stays, it committed earlier).
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM audit.entries WHERE entity_id = '{membershipId}' AND action = 'accepted'"));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM audit.entries WHERE entity_id = '{membershipId}' AND entity_type = 'TenantMembership' AND action = 'Updated'"));

        // The control: the link is still valid (nothing committed), and with the trail accepting writes the acceptance goes through.
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), invited);
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM audit.entries WHERE entity_id = '{membershipId}' AND action = 'accepted'"));
    }

    [Fact]
    public async Task A_failed_company_event_rolls_the_profile_change_back()
    {
        var (tenant, _, _, browser) = await OpenCompanyAsync("atomic-profile");
        var companyId = tenant.Value.ToString();

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await InstallEventFailureAsync(owner, "identity.company");
        HttpResponseMessage failed;
        try
        {
            failed = await BffHarness.PutJsonAsync(browser, "/api/identity/company", new { name = "Changed" });
        }
        finally
        {
            await DropEventFailureAsync(owner);
        }

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(["Acme"], await TestDatabase.StringsAsync(owner, $"SELECT name FROM identity.tenants WHERE id = '{companyId}'", Ct));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM audit.entries WHERE entity_type = 'identity.company' AND entity_id = '{companyId}'"));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM audit.entries WHERE entity_type = 'Tenant' AND entity_id = '{companyId}' AND action = 'Updated'"));

        // The control: with the trail accepting writes the change and its event commit together.
        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.PutJsonAsync(browser, "/api/identity/company", new { name = "Changed" })).StatusCode);
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM audit.entries WHERE entity_type = 'identity.company' AND entity_id = '{companyId}' AND action = 'profile_updated'"));
    }

    [Fact]
    public async Task A_failed_company_event_rolls_the_display_format_change_back()
    {
        var (tenant, _, _, browser) = await OpenCompanyAsync("atomic-format");
        var companyId = tenant.Value.ToString();
        var body = Identity.DisplayFormatTests.Format(",", "\u00a0", "dd.MM.yyyy");

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await InstallEventFailureAsync(owner, "identity.company");
        HttpResponseMessage failed;
        try
        {
            failed = await Identity.DisplayFormatTests.PutAsync(browser, body);
        }
        finally
        {
            await DropEventFailureAsync(owner);
        }

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM identity.tenants WHERE id = '{companyId}' AND display_format IS NULL"));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM audit.entries WHERE entity_type = 'identity.company' AND entity_id = '{companyId}'"));

        // The control: with the trail accepting writes the change and its event commit together.
        Assert.Equal(HttpStatusCode.NoContent, (await Identity.DisplayFormatTests.PutAsync(browser, body)).StatusCode);
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM identity.tenants WHERE id = '{companyId}' AND display_format IS NOT NULL"));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM audit.entries WHERE entity_type = 'identity.company' AND entity_id = '{companyId}' AND action = 'format_updated'"));
    }

    [Fact]
    public async Task A_failed_email_confirmation_event_leaves_the_address_unconfirmed()
    {
        var email = NewEmail("confirm");
        await _harness.SignUpAsync(email);
        var userId = Guid.Parse((await ScalarAsync($"SELECT id::text FROM identity.\"AspNetUsers\" WHERE email = '{email}'"))!);
        var link = BffHarness.Link(_harness.Emails.Messages.Last(m => m.To == email && m.Subject == "Confirm your ErpCore account").Text);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await InstallEventFailureAsync(owner, "identity.account", "global_entries");
        HttpResponseMessage confirmed;
        try
        {
            confirmed = await _harness.NewBrowser().GetAsync(link.PathAndQuery, Ct);
        }
        finally
        {
            await DropEventFailureAsync(owner);
        }

        Assert.Equal(HttpStatusCode.InternalServerError, confirmed.StatusCode);
        Assert.Equal(["false"], await TestDatabase.StringsAsync(owner, $"SELECT email_confirmed::text FROM identity.\"AspNetUsers\" WHERE id = '{userId}'", Ct));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM audit.global_entries WHERE user_id = '{userId}' AND action = 'email_confirmed'"));

        // The control: nothing committed, so the same link still works, and with the trail accepting writes it confirms and records.
        Assert.Equal(HttpStatusCode.OK, (await _harness.NewBrowser().GetAsync(link.PathAndQuery, Ct)).StatusCode);
        Assert.Equal(["true"], await TestDatabase.StringsAsync(owner, $"SELECT email_confirmed::text FROM identity.\"AspNetUsers\" WHERE id = '{userId}'", Ct));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM audit.global_entries WHERE user_id = '{userId}' AND action = 'email_confirmed'"));
    }

    [Fact]
    public async Task A_failed_password_reset_event_keeps_the_old_password()
    {
        var email = NewEmail("reset");
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        var userId = Guid.Parse((await ScalarAsync($"SELECT id::text FROM identity.\"AspNetUsers\" WHERE email = '{email}'"))!);
        var hashBefore = await ScalarAsync($"SELECT password_hash FROM identity.\"AspNetUsers\" WHERE id = '{userId}'");

        var browser = _harness.NewBrowser();
        var forgot = await (await browser.GetAsync("/Account/ForgotPassword", Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync("/Account/ForgotPassword", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(forgot, "__RequestVerificationToken"),
        }), Ct)).StatusCode);
        var link = BffHarness.Link(_harness.Emails.Messages.Last(m => m.To == email && m.Subject == "Reset your ErpCore password").Text);
        var query = System.Web.HttpUtility.ParseQueryString(link.Query);
        const string newPassword = "N3w!Passw0rd#ABC";

        async Task<HttpResponseMessage> ResetAsync()
        {
            var client = _harness.NewBrowser();
            var html = await (await client.GetAsync(link.PathAndQuery, Ct)).Content.ReadAsStringAsync(Ct);
            return await client.PostAsync("/Account/ResetPassword", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["UserId"] = query["userId"]!,
                ["Code"] = query["code"]!,
                ["NewPassword"] = newPassword,
                ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
            }), Ct);
        }

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await InstallEventFailureAsync(owner, "identity.account", "global_entries");
        HttpResponseMessage reset;
        try
        {
            reset = await ResetAsync();
        }
        finally
        {
            await DropEventFailureAsync(owner);
        }

        Assert.Equal(HttpStatusCode.InternalServerError, reset.StatusCode);
        Assert.Equal(hashBefore, await ScalarAsync($"SELECT password_hash FROM identity.\"AspNetUsers\" WHERE id = '{userId}'"));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM audit.global_entries WHERE user_id = '{userId}' AND action = 'password_reset'"));

        // The control: the link is still valid (the security stamp did not change), and with the trail accepting writes the reset goes through.
        Assert.Contains("The password is saved", await (await ResetAsync()).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.NotEqual(hashBefore, await ScalarAsync($"SELECT password_hash FROM identity.\"AspNetUsers\" WHERE id = '{userId}'"));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM audit.global_entries WHERE user_id = '{userId}' AND action = 'password_reset'"));
    }

    private static string NewEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@example.com";

    /// <summary>A unique user agent, so a test finds exactly the rows its own requests wrote.</summary>
    private static string MarkClient(HttpClient client)
    {
        var marker = $"identity-event-{Guid.NewGuid():N}";
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.ParseAdd(marker);
        return marker;
    }

    /// <summary>A fresh company with its admin signed in in a browser of its own.</summary>
    private async Task<(TenantId Tenant, string Admin, Guid AdminId, HttpClient Browser)> OpenCompanyAsync(string prefix)
    {
        var admin = NewEmail(prefix);
        var tenant = await _harness.SignUpAsync(admin);
        await _harness.ConfirmAsync(admin);
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, admin);
        return (tenant, admin, await UserIdAsync(admin), browser);
    }

    private static async Task<Guid> InviteMemberAsync(HttpClient browser, string email)
    {
        var response = await BffHarness.InviteAsync(browser, email, ["Sales"]);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return BffHarness.Json(await response.Content.ReadAsStringAsync(Ct)).GetProperty("membershipId").GetGuid();
    }

    private sealed record EventRow(Guid? TenantId, Guid? UserId, string Action, string Changes);

    private async Task<List<EventRow>> EventRowsAsync(string entityType, string entityId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await using var command = owner.CreateCommand();
        command.CommandText = "SELECT tenant_id, user_id, action, changes::text FROM audit.entries WHERE entity_type = @type AND entity_id = @id ORDER BY occurred_at, id";
        command.Parameters.AddWithValue("type", entityType);
        command.Parameters.AddWithValue("id", entityId);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new List<EventRow>();
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(new EventRow(
                reader.IsDBNull(0) ? null : reader.GetGuid(0),
                reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3)));
        }

        return rows;
    }

    private async Task<Guid> UserIdAsync(string email)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await using var command = owner.CreateCommand();
        command.CommandText = "SELECT id FROM identity.\"AspNetUsers\" WHERE email = @email";
        command.Parameters.AddWithValue("email", email);
        return (Guid)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    private async Task<string?> ScalarAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(sql, owner);
        return (string?)await command.ExecuteScalarAsync(Ct);
    }

    private static async Task InstallEventFailureAsync(NpgsqlConnection owner, string entityType, string table = "entries") =>
        await TestDatabase.ExecuteAsync(
            owner,
            $$"""
            CREATE FUNCTION test_fail_identity_event() RETURNS trigger AS $$
            BEGIN
              IF NEW.entity_type = '{{entityType}}' THEN
                RAISE EXCEPTION 'fault injection: the security event cannot be saved';
              END IF;
              RETURN NEW;
            END;
            $$ LANGUAGE plpgsql;
            CREATE TRIGGER test_fail_identity_event BEFORE INSERT ON audit.{{table}}
              FOR EACH ROW EXECUTE FUNCTION test_fail_identity_event();
            """,
            Ct);

    private static Task<int> DropEventFailureAsync(NpgsqlConnection owner) =>
        TestDatabase.ExecuteAsync(
            owner,
            "DROP TRIGGER IF EXISTS test_fail_identity_event ON audit.entries; DROP TRIGGER IF EXISTS test_fail_identity_event ON audit.global_entries; DROP FUNCTION IF EXISTS test_fail_identity_event();",
            Ct);

    private static async Task<HttpResponseMessage> PutLogoAsync(HttpClient client, byte[] bytes, string fileName, string contentType)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/identity/company/logo")
        {
            Content = new MultipartFormDataContent
            {
                { new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue(contentType) } }, "file", fileName },
            },
        };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(client));
        return await client.SendAsync(request, Ct);
    }

    private static string? FieldOf(EventRow row, string name)
    {
        using var changes = JsonDocument.Parse(row.Changes);
        return Field(changes.RootElement.EnumerateArray().ToList(), name);
    }

    private static string? Field(List<JsonElement> fields, string name) =>
        fields.Single(f => f.GetProperty("field").GetString() == name).GetProperty("new").GetString();

    /// <summary>The row's shape: the fixed field set, no old value, the raw address and agent, and none of the secrets it must never carry.</summary>
    private static void AssertClean(EventRow row, string[] allowed, string marker, params string[] secrets)
    {
        using var changes = JsonDocument.Parse(row.Changes);
        var fields = changes.RootElement.EnumerateArray().ToList();
        var names = fields.Select(f => f.GetProperty("field").GetString()!).ToList();
        Assert.Contains("ip", names);
        Assert.Contains("userAgent", names);
        Assert.All(names, name => Assert.Contains(name, allowed));
        Assert.All(fields, f => Assert.Equal(JsonValueKind.Null, f.GetProperty("old").ValueKind));
        Assert.Equal(ClientAddress.ToString(), Field(fields, "ip"));
        Assert.Equal(marker, Field(fields, "userAgent"));
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, row.Changes, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The test server has no remote address; every request comes from this one.</summary>
    private sealed class RemoteAddressStartupFilter(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                context.Connection.RemoteIpAddress = address;
                await following(context);
            });
            next(app);
        };
    }
}
