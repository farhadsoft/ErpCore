using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Workers without an email address (ERPCO-782): the administrator creates them, the first password works once and gives no session,
/// every failed sign-in gets the same answer, and a new first password is given only for an account this company made.
/// </summary>
public sealed class WorkerSignInTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_worker_gets_no_session_with_the_first_password_and_signs_in_with_their_own()
    {
        var admin = await AdminAsync(_harness, _harness.Client);
        var created = await CreateAsync(_harness.Client, "  Kassİr1 ");
        Assert.Matches("^kassir1@[0-9]{6}$", created.SignInName);
        Assert.Matches("^[a-z2-9]{4}-[a-z2-9]{4}-[a-z2-9]{4}$", created.FirstPassword);

        var listed = await MemberAsync(_harness.Client, created.SignInName);
        Assert.Equal("Active", listed.GetProperty("status").GetString());
        var worker = listed.GetProperty("worker");
        Assert.Equal("Aysel Aliyeva", worker.GetProperty("personName").GetString());
        Assert.Equal(admin, worker.GetProperty("passwordGivenBy").GetString());
        Assert.True(worker.GetProperty("firstPasswordUnused").GetBoolean());
        Assert.True(worker.GetProperty("mayGiveNewPassword").GetBoolean());
        var code = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/members/sign-in-code", Ct);
        Assert.Equal(created.SignInName, "kassir1@" + code.GetProperty("code").GetString());

        // The first password, typed as capitals without the hyphens, leads to the second page and nowhere else.
        var browser = _harness.NewBrowser();
        var typed = created.FirstPassword.Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        var first = await PostSignInAsync(browser, created.SignInName, typed);
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.StartsWith("/Account/OwnPassword", BffHarness.PathOf(first), StringComparison.Ordinal);
        await AssertNoSessionAsync(browser);

        var form = await OwnPasswordFormAsync(browser);
        Assert.Contains(created.SignInName, form.Html, StringComparison.Ordinal);

        // Everything that is wrong, at once.
        var bad = await BodyAsync(await PostOwnPasswordAsync(browser, form.Token, "kassir1"));
        Assert.Contains("it has 7 characters, at least 10 are needed", bad, StringComparison.Ordinal);
        Assert.Contains("it contains your name (kassir1)", bad, StringComparison.Ordinal);
        Assert.Contains("it is too common", bad, StringComparison.Ordinal);
        Assert.Contains(
            "same as the first one",
            await BodyAsync(await PostOwnPasswordAsync(browser, form.Token, created.FirstPassword)),
            StringComparison.Ordinal);
        await AssertNoSessionAsync(browser);

        // A second open page of the same step, to see below that it is dead once a password is chosen.
        var second = _harness.NewBrowser();
        await PostSignInAsync(second, created.SignInName, created.FirstPassword);
        var secondForm = await OwnPasswordFormAsync(second);

        var saved = await PostOwnPasswordAsync(browser, form.Token, Own);
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal("/", BffHarness.PathOf(saved));

        await BffHarness.LoginAsync(browser, created.SignInName, Own);
        Assert.Equal(created.SignInName, (await browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct)).GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/sales/invoices", Ct)).StatusCode);

        // The first password is dead, and the ticket of the second open page with it.
        Assert.Equal(Refusal, ErrorOf(await BodyAsync(await PostSignInAsync(_harness.NewBrowser(), created.SignInName, created.FirstPassword))));
        Assert.Contains(
            "This step is not valid any more",
            await BodyAsync(await PostOwnPasswordAsync(second, secondForm.Token, "another long enough one")),
            StringComparison.Ordinal);

        var after = await MemberAsync(_harness.Client, created.SignInName);
        Assert.False(after.GetProperty("worker").GetProperty("firstPasswordUnused").GetBoolean());

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var trail = await TestDatabase.StringsAsync(
            owner,
            $"SELECT action || ' ' || changes::text FROM audit.entries WHERE entity_type = 'identity.worker' AND entity_id = '{listed.GetProperty("userId").GetGuid()}' ORDER BY action",
            Ct);
        Assert.Equal(TrailActions, trail.Select(row => row.Split(' ')[0]));
        Assert.DoesNotContain(trail, row => row.Contains(Own, StringComparison.Ordinal) || row.Contains(created.FirstPassword, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Every_failed_sign_in_gets_the_same_answer()
    {
        await AdminAsync(_harness, _harness.Client);

        // A second company, so that a name without its code names nobody here.
        await AdminAsync(_harness, _harness.NewBrowser());
        var created = await CreateAsync(_harness.Client, "kassir1");
        var otherCode = created.SignInName.EndsWith("000000", StringComparison.Ordinal) ? "000001" : "000000";

        foreach (var (name, password) in new[]
        {
            (created.SignInName, "wrong-first-pass"),
            ("nobody@" + created.SignInName[^6..], created.FirstPassword),
            ("kassir1@" + otherCode, created.FirstPassword),
            ("kassir1", created.FirstPassword),
            ("nobody@example.com", created.FirstPassword),
        })
        {
            Assert.Equal(Refusal, ErrorOf(await BodyAsync(await PostSignInAsync(_harness.NewBrowser(), name, password))));
        }

        // Five wrong passwords lock the account; the right one then answers like a wrong one, however the name is spelled.
        var browser = _harness.NewBrowser();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await PostSignInAsync(browser, created.SignInName, "wrong-first-pass");
        }

        var locked = await PostSignInAsync(browser, "KASSIR1@" + created.SignInName[^6..], created.FirstPassword);
        Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        Assert.Equal(Refusal, ErrorOf(await BodyAsync(locked)));
    }

    [Fact]
    public async Task The_same_name_lives_in_two_companies_and_is_taken_once_in_one()
    {
        await AdminAsync(_harness, _harness.Client);
        var other = _harness.NewBrowser();
        await AdminAsync(_harness, other);

        var here = await CreateAsync(_harness.Client, "kassir1");
        var there = await CreateAsync(other, "kassir1");
        Assert.NotEqual(here.SignInName, there.SignInName);

        // Each password opens its own account only.
        Assert.Equal(Refusal, ErrorOf(await BodyAsync(await PostSignInAsync(_harness.NewBrowser(), there.SignInName, here.FirstPassword))));
        Assert.Equal(HttpStatusCode.Redirect, (await PostSignInAsync(_harness.NewBrowser(), there.SignInName, there.FirstPassword)).StatusCode);

        var taken = await PostWorkerAsync(_harness.Client, "KASSIR1", "Sales");
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("identity.user_name_taken", Code(await BodyAsync(taken)));
    }

    [Fact]
    public async Task Creating_a_worker_says_everything_that_is_wrong_at_once()
    {
        await AdminAsync(_harness, _harness.Client);

        var refused = await BffHarness.PostJsonAsync(
            _harness.Client,
            "/api/identity/members/workers",
            new { personName = " ", userName = "a!", roles = Array.Empty<string>() });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var problem = JsonDocument.Parse(await BodyAsync(refused));
        Assert.Equal(
            ["identity.person_name_empty", "identity.user_name_character", "identity.user_name_length", "identity.roles_empty"],
            problem.RootElement.GetProperty("faults").EnumerateArray().Select(fault => fault.GetProperty("code").GetString()!));
    }

    [Fact]
    public async Task A_new_workers_selling_limit_is_written_with_the_account()
    {
        await AdminAsync(_harness, _harness.Client);

        var created = await BffHarness.PostJsonAsync(
            _harness.Client,
            "/api/identity/members/workers",
            new { personName = "Aysel Aliyeva", userName = "kassir1", roles = SalesOnly, sellingLimit = new { maxDiscountPercent = "7.50" } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await BodyAsync(created));
        var membership = BffHarness.Json(await BodyAsync(created)).GetProperty("membershipId").GetGuid();

        var limit = await _harness.Client.GetFromJsonAsync<JsonElement>($"/api/identity/members/{membership}/selling-limit", Ct);
        Assert.True(limit.GetProperty("limited").GetBoolean());
        Assert.Equal(7.5m, decimal.Parse(limit.GetProperty("maxDiscountPercent").GetString()!, System.Globalization.CultureInfo.InvariantCulture));

        // Every fault of the limit comes with the others, and no account is made.
        var refused = await BffHarness.PostJsonAsync(
            _harness.Client,
            "/api/identity/members/workers",
            new
            {
                personName = " ",
                userName = "kassir2",
                roles = SalesOnly,
                sellingLimit = new { priceListId = Guid.NewGuid(), maxDiscountPercent = "101" },
            });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var problem = JsonDocument.Parse(await BodyAsync(refused));
        Assert.Equal(
            ["identity.person_name_empty", "identity.max_discount_invalid", "identity.price_list_not_found"],
            problem.RootElement.GetProperty("faults").EnumerateArray().Select(fault => fault.GetProperty("code").GetString()!));
        var members = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        Assert.DoesNotContain(members.EnumerateArray(), member => member.GetProperty("email").GetString()!.StartsWith("kassir2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_person_name_with_a_hidden_character_is_refused()
    {
        await AdminAsync(_harness, _harness.Client);

        var refused = await BffHarness.PostJsonAsync(
            _harness.Client,
            "/api/identity/members/workers",
            new { personName = "Aysel \u202EAliyeva", userName = "kassir1", roles = SalesOnly });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var fault = Assert.Single(BffHarness.Json(await BodyAsync(refused)).GetProperty("faults").EnumerateArray().ToList());
        Assert.Equal("personName", fault.GetProperty("field").GetString());
        Assert.Equal("identity.person_name_characters", fault.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_worker_never_holds_a_role_that_administers()
    {
        await AdminAsync(_harness, _harness.Client);

        var created = await PostWorkerAsync(_harness.Client, "boss", "Admin");
        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
        Assert.Equal("identity.role_needs_email", Code(await BodyAsync(created)));

        var worker = await CreateAsync(_harness.Client, "kassir1");
        var changed = await _harness.PutJsonAsync($"/api/identity/members/{worker.MembershipId}/roles", new { roles = AdminOnly });
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
        var refusal = await BodyAsync(changed);
        Assert.Equal("identity.role_needs_email", Code(refusal));
        Assert.Contains($"{worker.SignInName}: the roles were not changed.", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_character_a_user_name_cannot_hold_is_named_once()
    {
        await AdminAsync(_harness, _harness.Client);

        var refused = await PostWorkerAsync(_harness.Client, "əli məmməd", "Sales");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var fault = Assert.Single(BffHarness.Json(await BodyAsync(refused)).GetProperty("faults").EnumerateArray().ToList());
        Assert.Equal("ə,  ", fault.GetProperty("value").GetString());
    }

    [Fact]
    public async Task A_worker_disabled_before_the_own_password_is_told_to_ask_the_administrator()
    {
        await AdminAsync(_harness, _harness.Client);
        var created = await CreateAsync(_harness.Client, "kassir1");
        var browser = _harness.NewBrowser();
        await PostSignInAsync(browser, created.SignInName, created.FirstPassword);
        var form = await OwnPasswordFormAsync(browser);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _harness.PostJsonAsync($"/api/identity/members/{created.MembershipId}/disable", new { })).StatusCode);

        Assert.Contains(
            "your account is disabled. Ask your administrator.",
            await BodyAsync(await PostOwnPasswordAsync(browser, form.Token, Own)),
            StringComparison.Ordinal);
        await AssertNoSessionAsync(browser);
    }

    [Fact]
    public async Task A_new_first_password_is_given_only_for_an_account_this_company_made_and_alone_holds()
    {
        var admin = await AdminAsync(_harness, _harness.Client);
        var other = _harness.NewBrowser();
        await AdminAsync(_harness, other);

        // Oneself.
        var own = (await MemberAsync(_harness.Client, admin)).GetProperty("membershipId").GetGuid();
        await AssertRefusedAsync(_harness.Client, own, HttpStatusCode.Forbidden, "identity.cannot_reset_own_password");

        // A member who has an email address of their own.
        var invited = $"seller-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), invited);
        var seller = (await MemberAsync(_harness.Client, invited)).GetProperty("membershipId").GetGuid();
        await AssertRefusedAsync(_harness.Client, seller, HttpStatusCode.Forbidden, "identity.worker_password_not_allowed");

        // Another company's worker is not there at all.
        var foreign = await CreateAsync(other, "kassir1");
        await AssertRefusedAsync(_harness.Client, foreign.MembershipId, HttpStatusCode.NotFound, "identity.member_not_found");

        // A disabled worker.
        var disabled = await CreateAsync(_harness.Client, "former");
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _harness.PostJsonAsync($"/api/identity/members/{disabled.MembershipId}/disable", new { })).StatusCode);
        await AssertRefusedAsync(_harness.Client, disabled.MembershipId, HttpStatusCode.Conflict, "identity.member_disabled");
        Assert.Equal(Refusal, ErrorOf(await BodyAsync(await SignInOwnBrowserAsync(disabled.SignInName, "wrong-first-pass"))));

        // A worker who has since become a member of another company too.
        var shared = await CreateAsync(_harness.Client, "shared");
        var userId = (await MemberAsync(_harness.Client, shared.SignInName)).GetProperty("userId").GetGuid();
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            var elsewhere = (await other.GetFromJsonAsync<JsonElement>("/bff/user", Ct)).GetProperty("tenantId").GetGuid();
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_memberships (id, user_id, tenant_id, status, created_at) VALUES (gen_random_uuid(), '{userId}', '{elsewhere}', 'Active', now())",
                Ct);
        }

        await AssertRefusedAsync(_harness.Client, shared.MembershipId, HttpStatusCode.Forbidden, "identity.worker_password_not_allowed");
    }

    [Fact]
    public async Task A_member_manager_cannot_take_over_a_worker_who_holds_more()
    {
        await AdminAsync(_harness, _harness.Client);
        var accountant = await CreateAsync(_harness.Client, "books", "Accountant");
        var seller = await CreateAsync(_harness.Client, "kassir1");
        var managerEmail = $"manager-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(managerEmail, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), managerEmail);
        await GrantManagerAsync(managerEmail);
        var manager = _harness.NewBrowser();
        await BffHarness.LoginAsync(manager, managerEmail);

        Assert.False((await MemberAsync(manager, accountant.SignInName)).GetProperty("worker").GetProperty("mayGiveNewPassword").GetBoolean());
        await AssertRefusedAsync(manager, accountant.MembershipId, HttpStatusCode.Forbidden, "identity.cannot_manage_higher_member");
        Assert.True((await MemberAsync(manager, seller.SignInName)).GetProperty("worker").GetProperty("mayGiveNewPassword").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await GiveFirstPasswordAsync(manager, seller.MembershipId)).StatusCode);

        // Nor may they create one who would hold more than they do.
        var more = await PostWorkerAsync(manager, "more", "Accountant");
        Assert.Equal(HttpStatusCode.Forbidden, more.StatusCode);
        Assert.Equal("identity.cannot_grant_unheld_permission", Code(await BodyAsync(more)));
    }

    [Fact]
    public async Task A_new_first_password_ends_the_sessions_the_tokens_and_the_old_password()
    {
        await AdminAsync(_harness, _harness.Client);
        var created = await CreateAsync(_harness.Client, "kassir1");
        var browser = _harness.NewBrowser();
        await SetOwnPasswordAsync(browser, created);
        await BffHarness.LoginAsync(browser, created.SignInName, Own);
        var code = await _harness.AuthorizationCodeAsync(browser, "openid offline_access");
        var redeemed = await _harness.RedeemAsync(code);
        Assert.Equal(HttpStatusCode.OK, redeemed.StatusCode);
        var refreshed = await _harness.RefreshAsync(BffHarness.Json(await BodyAsync(redeemed)).GetProperty("refresh_token").GetString()!);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var token = BffHarness.Json(await BodyAsync(refreshed)).GetProperty("refresh_token").GetString()!;

        var given = await GiveFirstPasswordAsync(_harness.Client, created.MembershipId);
        Assert.Equal(HttpStatusCode.OK, given.StatusCode);
        Assert.True(given.Headers.CacheControl!.NoStore);
        var fresh = BffHarness.Json(await BodyAsync(given)).GetProperty("firstPassword").GetString()!;

        Assert.Equal(HttpStatusCode.BadRequest, (await _harness.RefreshAsync(token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/sales/invoices", Ct)).StatusCode);
        Assert.Equal(Refusal, ErrorOf(await BodyAsync(await SignInOwnBrowserAsync(created.SignInName, Own))));
        var again = await SignInOwnBrowserAsync(created.SignInName, fresh);
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        Assert.StartsWith("/Account/OwnPassword", BffHarness.PathOf(again), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_new_first_password_ends_a_second_page_already_open()
    {
        await AdminAsync(_harness, _harness.Client);
        var created = await CreateAsync(_harness.Client, "kassir1");
        var browser = _harness.NewBrowser();
        await PostSignInAsync(browser, created.SignInName, created.FirstPassword);
        var form = await OwnPasswordFormAsync(browser);

        Assert.Equal(HttpStatusCode.OK, (await GiveFirstPasswordAsync(_harness.Client, created.MembershipId)).StatusCode);

        Assert.Contains(
            "This step is not valid any more",
            await BodyAsync(await PostOwnPasswordAsync(browser, form.Token, Own)),
            StringComparison.Ordinal);
        await AssertNoSessionAsync(browser);
    }

    [Fact]
    public async Task The_browser_remembers_the_company_code_until_it_is_told_to_forget_it()
    {
        await AdminAsync(_harness, _harness.Client);
        await AdminAsync(_harness, _harness.NewBrowser());
        var created = await CreateAsync(_harness.Client, "kassir1");
        var code = created.SignInName[^6..];
        var browser = _harness.NewBrowser();

        // The first password alone does not teach the browser the code; a finished sign-in does.
        await PostSignInAsync(browser, created.SignInName, created.FirstPassword);
        Assert.DoesNotContain("remembers the company code", await BodyAsync(await browser.GetAsync("/Account/Login", Ct)), StringComparison.Ordinal);
        var form = await OwnPasswordFormAsync(browser);
        Assert.Equal(HttpStatusCode.Redirect, (await PostOwnPasswordAsync(browser, form.Token, Own)).StatusCode);

        var page = await BodyAsync(await browser.GetAsync("/Account/Login", Ct));
        Assert.Contains($"remembers the company code ({code})", page, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, (await PostSignInAsync(browser, "kassir1", Own)).StatusCode);

        var forgotten = await BodyAsync(await browser.PostAsync(
            "/Account/Login?handler=Forget",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = BffHarness.HiddenValue(page, "__RequestVerificationToken"),
            }),
            Ct));
        Assert.DoesNotContain("remembers the company code", forgotten, StringComparison.Ordinal);
        Assert.Equal(Refusal, ErrorOf(await BodyAsync(await PostSignInAsync(browser, "kassir1", Own))));
    }

    [Fact]
    public async Task A_first_password_stops_working_after_seven_days()
    {
        await AdminAsync(_harness, _harness.Client);
        var created = await CreateAsync(_harness.Client, "kassir1");
        var browser = _harness.NewBrowser();

        _harness.Clock.Advance(TimeSpan.FromDays(9));

        var refused = await BodyAsync(await PostSignInAsync(browser, created.SignInName, created.FirstPassword));
        Assert.Contains("The first password has expired", refused, StringComparison.Ordinal);
        await AssertNoSessionAsync(browser);
    }

    private static readonly string[] AdminOnly = ["Admin"];

    private static readonly string[] SalesOnly = ["Sales"];

    private static readonly string[] TrailActions = ["password_chosen", "password_given", "worker_created"];

    internal const string Own = "blue kettle on the shelf";

    private const string Refusal =
        "The email, user name or password is not correct, or there were too many attempts. Try again in a while. A worker asks the administrator for a new first password; with an email you can reset your password.";

    internal static async Task<string> AdminAsync(BffHarness harness, HttpClient browser)
    {
        var email = $"admin-{Guid.NewGuid():N}@example.com";
        await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);
        await BffHarness.LoginAsync(browser, email);
        return email;
    }

    internal static Task<HttpResponseMessage> PostWorkerAsync(HttpClient client, string userName, string role) =>
        BffHarness.PostJsonAsync(client, "/api/identity/members/workers", new { personName = "Aysel Aliyeva", userName, roles = new[] { role } });

    internal static async Task<Worker> CreateAsync(HttpClient client, string userName, string role = "Sales")
    {
        var response = await PostWorkerAsync(client, userName, role);
        var body = await BodyAsync(response);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int) response.StatusCode}: {body}");
        Assert.True(response.Headers.CacheControl!.NoStore);
        var json = BffHarness.Json(body);
        return new Worker(
            json.GetProperty("membershipId").GetGuid(),
            json.GetProperty("signInName").GetString()!,
            json.GetProperty("firstPassword").GetString()!);
    }

    internal static async Task<HttpResponseMessage> PostSignInAsync(HttpClient browser, string typed, string password)
    {
        var html = await BodyAsync(await browser.GetAsync("/Account/Login?returnUrl=%2F", Ct));
        return await browser.PostAsync("/Account/Login", new FormUrlEncodedContent(BffHarness.LoginForm(html, typed, password)), Ct);
    }

    private Task<HttpResponseMessage> SignInOwnBrowserAsync(string typed, string password) =>
        PostSignInAsync(_harness.NewBrowser(), typed, password);

    private static async Task<(string Html, string Token)> OwnPasswordFormAsync(HttpClient browser)
    {
        var html = await BodyAsync(await browser.GetAsync("/Account/OwnPassword?returnUrl=%2F", Ct));
        return (html, BffHarness.HiddenValue(html, "__RequestVerificationToken"));
    }

    private static Task<HttpResponseMessage> PostOwnPasswordAsync(HttpClient browser, string antiforgery, string password) =>
        browser.PostAsync(
            "/Account/OwnPassword",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["NewPassword"] = password,
                ["ReturnUrl"] = "/",
                ["__RequestVerificationToken"] = antiforgery,
            }),
            Ct);

    internal static async Task SetOwnPasswordAsync(HttpClient browser, Worker worker)
    {
        await PostSignInAsync(browser, worker.SignInName, worker.FirstPassword);
        var form = await OwnPasswordFormAsync(browser);
        Assert.Equal(HttpStatusCode.Redirect, (await PostOwnPasswordAsync(browser, form.Token, Own)).StatusCode);
    }

    /// <summary>The token server holds no session for the browser: it is sent to the sign-in page, and the API refuses it.</summary>
    private static async Task AssertNoSessionAsync(HttpClient browser)
    {
        var login = await browser.GetAsync("/bff/login?returnUrl=%2F", Ct);
        var authorize = await browser.GetAsync(BffHarness.PathOf(login), Ct);
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        Assert.Contains("/Account/Login", BffHarness.PathOf(authorize), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/sales/invoices", Ct)).StatusCode);
    }

    private static Task<HttpResponseMessage> GiveFirstPasswordAsync(HttpClient client, Guid membershipId) =>
        BffHarness.PostJsonAsync(client, $"/api/identity/members/{membershipId}/first-password", new { });

    private static async Task AssertRefusedAsync(HttpClient client, Guid membershipId, HttpStatusCode status, string code)
    {
        var response = await GiveFirstPasswordAsync(client, membershipId);
        var body = await BodyAsync(response);
        Assert.True(response.StatusCode == status, $"{(int) response.StatusCode}: {body}");
        Assert.Equal(code, Code(body));
        Assert.DoesNotContain("firstPassword", body, StringComparison.Ordinal);
    }

    private static async Task<JsonElement> MemberAsync(HttpClient client, string signInName)
    {
        var members = await client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        return members.EnumerateArray().Single(member => member.GetProperty("email").GetString() == signInName);
    }

    /// <summary>Adds the two member permissions to what the member holds, as <c>MemberAdminTests</c> does.</summary>
    private async Task GrantManagerAsync(string email)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var user = $"SELECT id FROM identity.\"AspNetUsers\" WHERE email = '{email}'";
        var tenant = $"SELECT tenant_id FROM identity.tenant_memberships WHERE user_id = ({user})";
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_roles (id, tenant_id, name) SELECT gen_random_uuid(), ({tenant}), 'Manager'",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT r.id, p.permission, r.tenant_id FROM identity.tenant_roles r CROSS JOIN (VALUES ('identity.members.read'), ('identity.members.manage')) AS p(permission) WHERE r.name = 'Manager' AND r.tenant_id = ({tenant})",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.membership_roles (membership_id, role_id, tenant_id) SELECT m.id, r.id, m.tenant_id FROM identity.tenant_memberships m JOIN identity.tenant_roles r ON r.tenant_id = m.tenant_id AND r.name = 'Manager' WHERE m.user_id = ({user})",
            Ct);
    }

    private static async Task<string> BodyAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));

    private static string ErrorOf(string html)
    {
        var match = Regex.Match(html, "class=\"message error\" role=\"alert\">([^<]*)<");
        Assert.True(match.Success, "The page shows no error.");
        return match.Groups[1].Value.Trim();
    }

    private static string? Code(string problem) =>
        BffHarness.Json(problem).TryGetProperty("code", out var code) ? code.GetString() : null;

    internal sealed record Worker(Guid MembershipId, string SignInName, string FirstPassword);
}

/// <summary>On an installation with one company a worker's name is enough: the code needs no typing and no remembering.</summary>
public sealed class WorkerSignInOneCompanyTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task The_name_alone_signs_a_worker_in()
    {
        await using var harness = new BffHarness(postgres);
        await harness.InitializeAsync();
        await WorkerSignInTests.AdminAsync(harness, harness.Client);
        var created = await WorkerSignInTests.CreateAsync(harness.Client, "kassir1");

        var browser = harness.NewBrowser();
        var signedIn = await WorkerSignInTests.PostSignInAsync(browser, "Kassir1", created.FirstPassword);

        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.StartsWith("/Account/OwnPassword", BffHarness.PathOf(signedIn), StringComparison.Ordinal);
        var page = await browser.GetAsync("/Account/Login", TestContext.Current.CancellationToken);
        Assert.DoesNotContain(
            "remembers the company code",
            await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            StringComparison.Ordinal);
    }
}
