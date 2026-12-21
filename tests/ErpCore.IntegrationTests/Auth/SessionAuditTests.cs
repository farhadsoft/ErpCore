using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Audit.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The security events of a session: one row per login, failure, lockout, logout, refresh, switch and denial, with the
/// actor, the company where one is known, and the raw network fields — and never a secret. Global rows stay out of the company trail,
/// the rate limits bound the noise, and a failed event write fails the request.
/// </summary>
public sealed class SessionAuditTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private static readonly IPAddress ClientAddress = IPAddress.Parse("198.51.100.77");

    private static readonly string[] AllowedFields = ["ip", "userAgent", "reason", "requestedTenantId"];

    private readonly AuditFailSwitch _auditFail = new();

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, configureServices: services =>
            services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(ClientAddress)));
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_login_is_recorded_under_the_picked_company_with_the_actor_and_the_network_fields()
    {
        var marker = MarkClient(_harness.Client);
        var email = NewEmail();
        var tenant = await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        var userId = await UserIdAsync(_harness, email);

        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        var code = await _harness.AuthorizationCodeAsync(browser, "openid email profile offline_access");
        Assert.Equal(HttpStatusCode.OK, (await _harness.RedeemAsync(code)).StatusCode);

        // One row per code exchange: the browser walk's backchannel exchange and the test's own.
        var byActor = await RowsByActorAsync(_harness, "entries", userId);
        Assert.Equal(2, byActor.Count(r => r.Action == "login"));

        var row = SingleAction(await RowsAsync(_harness, "entries", marker), "login");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(userId, row.UserId);
        Assert.Equal(marker, FieldOf(row, "userAgent"));
        AssertClean(row, email, BffHarness.Password);
    }

    [Fact]
    public async Task A_failed_login_is_recorded_globally_without_the_address_or_the_password()
    {
        var marker = MarkClient(_harness.Client);
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        var userId = await UserIdAsync(_harness, email);
        var stranger = NewEmail();

        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(stranger, "Wrong-password-1A!")).StatusCode);

        var rows = (await RowsAsync(_harness, "global_entries", marker)).Where(r => r.Action == "login_failed").ToList();
        Assert.Equal(2, rows.Count);
        var known = Assert.Single(rows, r => r.UserId == userId);
        AssertReason(known, "identity.invalid_credentials");
        AssertClean(known, email, "Wrong-password-1A!");
        var unknown = Assert.Single(rows, r => r.UserId is null);
        AssertReason(unknown, "identity.invalid_credentials");
        AssertClean(unknown, stranger, "Wrong-password-1A!");
    }

    [Fact]
    public async Task An_unconfirmed_sign_in_is_recorded_with_its_reason()
    {
        var marker = MarkClient(_harness.Client);
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        var userId = await UserIdAsync(_harness, email);

        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(email)).StatusCode);

        var row = SingleAction(await RowsAsync(_harness, "global_entries", marker), "login_failed");
        Assert.Equal(userId, row.UserId);
        AssertReason(row, "identity.email_not_confirmed");
        AssertClean(row, email, BffHarness.Password);
    }

    [Fact]
    public async Task A_lockout_is_recorded_once_when_the_failed_attempts_lock_the_account()
    {
        var marker = MarkClient(_harness.Client);
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        var userId = await UserIdAsync(_harness, email);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);
        }

        // The account is locked now: one more attempt is refused without counting another failure.
        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);

        var rows = (await RowsAsync(_harness, "global_entries", marker)).Where(r => r.Action is "login_failed" or "lockout").ToList();
        Assert.Equal(5, rows.Count(r => r.Action == "login_failed"));
        Assert.Equal(4, rows.Count(r => r.Action == "login_failed" && ReasonOf(r) == "identity.invalid_credentials"));
        Assert.Equal(1, rows.Count(r => r.Action == "login_failed" && ReasonOf(r) == "identity.locked_out"));
        var lockout = SingleAction(rows, "lockout");
        Assert.Equal(userId, lockout.UserId);
        AssertReason(lockout, "identity.locked_out");
        AssertClean(lockout, email, "Wrong-password-1A!");
    }

    [Fact]
    public async Task A_logout_is_recorded_under_the_session_company_and_the_end_session_leg_writes_no_second_row()
    {
        var marker = MarkClient(_harness.Client);
        var email = NewEmail();
        var tenant = await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        var userId = await UserIdAsync(_harness, email);

        var logout = await _harness.Client.PostAsync(
            "/bff/logout",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = await _harness.XsrfTokenAsync() }),
            Ct);
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);

        // The protocol leg: endsession clears the token server's session and writes no second logout row.
        var endSession = await _harness.Client.GetAsync(BffHarness.PathOf(logout), Ct);
        Assert.Equal(HttpStatusCode.Redirect, endSession.StatusCode);

        var row = SingleAction(await RowsAsync(_harness, "entries", marker), "logout");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(userId, row.UserId);
        Assert.Equal(marker, FieldOf(row, "userAgent"));
        AssertClean(row, email, BffHarness.Password);
    }

    [Fact]
    public async Task A_token_refresh_is_recorded_once_per_dedupe_window()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["Audit__RefreshDedupeSeconds"] = "1",
        }, services => services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(ClientAddress)));
        await harness.InitializeAsync();

        var marker = MarkClient(harness.Client);
        var email = NewEmail();
        var tenant = await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);
        await harness.LoginAsync(email);
        var userId = await UserIdAsync(harness, email);

        var first = await PkceRefreshTokenAsync(harness, harness.Client);
        var second = await RefreshOkAsync(harness, first);
        var third = await RefreshOkAsync(harness, second);

        var rows = await RowsAsync(harness, "entries", marker);
        var refresh = SingleAction(rows, "token_refresh");
        Assert.Equal(tenant.Value, refresh.TenantId);
        Assert.Equal(userId, refresh.UserId);
        Assert.Equal(marker, FieldOf(refresh, "userAgent"));
        AssertClean(refresh, email, BffHarness.Password, first, second);

        // Once the window passes, the next refresh writes again: keep refreshing until the second row is there, never a fixed wait.
        var token = third;
        await Eventually.UntilAsync(
            async _ =>
            {
                token = await RefreshOkAsync(harness, token);
                return (await RowsAsync(harness, "entries", marker)).Count(r => r.Action == "token_refresh");
            },
            count => count == 2,
            "the first refresh after the dedupe window writes a second token_refresh row",
            Ct);
    }

    [Fact]
    public async Task A_company_switch_is_recorded_under_the_target_company()
    {
        var email = NewEmail();
        var tenantA = await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        var userId = await UserIdAsync(_harness, email);
        var browser = _harness.NewBrowser();
        MarkClient(browser);
        await BffHarness.LoginAsync(browser, email);

        var adminB = NewEmail();
        var tenantB = await _harness.SignUpAsync(adminB, "Other");
        await _harness.ConfirmAsync(adminB);
        var browserB = _harness.NewBrowser();
        await BffHarness.LoginAsync(browserB, adminB);
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(browserB, email, ["Sales"])).StatusCode);

        // The invited user has a password: they accept on the invitations page, in their own session.
        var page = await browser.GetAsync("/Account/Invitations", Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(Ct);
        var accepted = await browser.PostAsync("/Account/Invitations", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["invitationId"] = BffHarness.HiddenValue(html, "invitationId"),
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), Ct);
        Assert.Contains("The invitation is accepted", await accepted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.SwitchAsync(browser, tenantB)).StatusCode);

        var rows = await RowsByActorAsync(_harness, "entries", userId);
        var switchRow = SingleAction(rows, "company_switch");
        Assert.Equal(tenantB.Value, switchRow.TenantId);
        Assert.NotEqual(tenantA.Value, switchRow.TenantId);
        Assert.Equal(userId, switchRow.UserId);
        AssertClean(switchRow, email, adminB, BffHarness.Password);
        Assert.DoesNotContain(rows, r => r.Action == "token_refresh");
    }

    [Fact]
    public async Task A_refresh_for_a_company_the_user_is_not_a_member_of_is_denied_and_recorded()
    {
        var marker = MarkClient(_harness.Client);
        var email = NewEmail();
        var tenant = await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        var userId = await UserIdAsync(_harness, email);
        var refreshToken = await PkceRefreshTokenAsync(_harness, _harness.Client);

        var stranger = TenantId.New();
        var denied = await _harness.RefreshAsync(refreshToken, stranger.Value);
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Equal("invalid_grant", BffHarness.Json(await denied.Content.ReadAsStringAsync(Ct)).GetProperty("error").GetString());

        // The row stays in the company the token was issued for; the id the caller named is only a field of it.
        var row = SingleAction(await RowsAsync(_harness, "entries", marker), "refresh_denied");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(userId, row.UserId);
        AssertReason(row, "membership_inactive");
        Assert.Equal(stranger.Value.ToString(), FieldOf(row, "requestedTenantId"));
        AssertClean(row, email, BffHarness.Password, refreshToken);
        Assert.Equal(0, await CountAsync(_harness, $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{stranger.Value}'"));
    }

    [Fact]
    public async Task A_refresh_naming_another_users_company_writes_nothing_into_that_company()
    {
        var email = NewEmail();
        var tenant = await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        var userId = await UserIdAsync(_harness, email);
        var refreshToken = await PkceRefreshTokenAsync(_harness, _harness.Client);

        // A real company the user does not belong to: a row there would show up in its owner's audit trail.
        var adminB = NewEmail();
        var tenantB = await _harness.SignUpAsync(adminB, "Other");
        await _harness.ConfirmAsync(adminB);

        var denied = await _harness.RefreshAsync(refreshToken, tenantB.Value);
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);

        var row = SingleAction(await RowsByActorAsync(_harness, "entries", userId), "refresh_denied");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(tenantB.Value.ToString(), FieldOf(row, "requestedTenantId"));
        Assert.Equal(0, await CountAsync(_harness, $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{tenantB.Value}' AND user_id = '{userId}'"));
    }

    [Fact]
    public async Task A_refresh_of_a_locked_out_account_is_denied_and_recorded()
    {
        var marker = MarkClient(_harness.Client);
        var email = NewEmail();
        var tenant = await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        var userId = await UserIdAsync(_harness, email);
        var refreshToken = await PkceRefreshTokenAsync(_harness, _harness.Client);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await _harness.PostLoginAsync(email, "Wrong-password-1A!");
        }

        var denied = await _harness.RefreshAsync(refreshToken);
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);

        var row = SingleAction(await RowsAsync(_harness, "entries", marker), "refresh_denied");
        Assert.Equal(tenant.Value, row.TenantId);
        Assert.Equal(userId, row.UserId);
        AssertReason(row, "user_invalid");
        AssertClean(row, email, BffHarness.Password, refreshToken);
    }

    [Fact]
    public async Task A_token_the_server_rejects_before_the_handler_writes_no_row()
    {
        var marker = MarkClient(_harness.Client);

        var garbageRefresh = await _harness.PostTokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = TestCallbacks.PkceClientId,
            ["refresh_token"] = "not-a-refresh-token",
        });
        Assert.Equal(HttpStatusCode.BadRequest, garbageRefresh.StatusCode);

        var garbageCode = await _harness.PostTokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = TestCallbacks.PkceClientId,
            ["redirect_uri"] = TestCallbacks.RedirectUri,
            ["code"] = "not-a-code",
            ["code_verifier"] = "not-a-verifier",
        });
        Assert.Equal(HttpStatusCode.BadRequest, garbageCode.StatusCode);

        Assert.Empty(await RowsAsync(_harness, "entries", marker));
        Assert.Empty(await RowsAsync(_harness, "global_entries", marker));
    }

    [Fact]
    public async Task A_password_reset_is_recorded_globally_without_the_password_or_the_link_code()
    {
        var marker = MarkClient(_harness.Client);
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        var userId = await UserIdAsync(_harness, email);

        var forgot = await _harness.Client.GetAsync("/Account/ForgotPassword", Ct);
        var forgotHtml = await forgot.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.PostAsync("/Account/ForgotPassword", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(forgotHtml, "__RequestVerificationToken"),
        }), Ct)).StatusCode);

        var message = _harness.Emails.Messages.Last(m => m.To == email && m.Subject == "Reset your ErpCore password");
        var link = BffHarness.Link(message.Text);
        var query = System.Web.HttpUtility.ParseQueryString(link.Query);
        var code = query["code"]!;

        var page = await _harness.Client.GetAsync(link.PathAndQuery, Ct);
        var html = await page.Content.ReadAsStringAsync(Ct);
        var newPassword = "N3w!Passw0rd#ABC";
        var reset = await _harness.Client.PostAsync("/Account/ResetPassword", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserId"] = query["userId"]!,
            ["Code"] = code,
            ["NewPassword"] = newPassword,
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), Ct);
        Assert.Contains("The password is saved", await reset.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var row = SingleAction(await RowsAsync(_harness, "global_entries", marker), "password_reset");
        Assert.Equal(userId, row.UserId);
        Assert.Equal(marker, FieldOf(row, "userAgent"));
        AssertClean(row, email, BffHarness.Password, newPassword, code);
    }

    [Fact]
    public async Task An_email_confirmation_is_recorded_globally_once()
    {
        var marker = MarkClient(_harness.Client);
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        var userId = await UserIdAsync(_harness, email);

        await _harness.ConfirmAsync(email);
        await _harness.ConfirmAsync(email);   // already confirmed: nothing happens, no second row

        var row = SingleAction(await RowsAsync(_harness, "global_entries", marker), "email_confirmed");
        Assert.Equal(userId, row.UserId);
        AssertClean(row, email, BffHarness.Password);
    }

    [Fact]
    public async Task A_login_storm_writes_one_row_per_attempt_that_reaches_the_page()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__Strict__PermitLimit"] = "4",
        }, services => services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(ClientAddress)));
        await harness.InitializeAsync();

        var marker = MarkClient(harness.Client);
        var email = NewEmail();
        await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);

        var page = await harness.Client.GetAsync("/Account/Login", Ct);
        var form = BffHarness.LoginForm(await page.Content.ReadAsStringAsync(Ct), email, "Wrong-password-1A!");

        // The page's permit budget is 4: the GET above and three POSTs reach the handler; the rest are refused before it.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(HttpStatusCode.OK, (await harness.Client.PostAsync("/Account/Login", new FormUrlEncodedContent(form), Ct)).StatusCode);
        }
        for (var attempt = 0; attempt < 2; attempt++)
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, (await harness.Client.PostAsync("/Account/Login", new FormUrlEncodedContent(form), Ct)).StatusCode);
        }

        var rows = (await RowsAsync(harness, "global_entries", marker)).Where(r => r.Action == "login_failed").ToList();
        Assert.Equal(3, rows.Count);
    }

    [Fact]
    public async Task The_email_limit_branch_writes_nothing_for_the_attempts_it_refuses()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__StrictEmail__PermitLimit"] = "2",
        }, services => services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(ClientAddress)));
        await harness.InitializeAsync();

        var marker = MarkClient(harness.Client);
        var email = NewEmail();
        await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);

        Assert.Equal(HttpStatusCode.OK, (await harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);

        // Like the refresh limiter: a limiter-rejected attempt writes nothing, so an unauthenticated storm cannot grow the trail.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, (await harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);
        }

        var rows = (await RowsAsync(harness, "global_entries", marker)).Where(r => r.Action == "login_failed").ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => AssertReason(row, "identity.invalid_credentials"));
        Assert.DoesNotContain(rows, r => ReasonOf(r) == "rate_limited");
    }

    [Fact]
    public async Task Failed_logins_for_unknown_addresses_write_one_row_per_client_address_per_window()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__Strict__PermitLimit"] = "100",
        }, services => services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(ClientAddress)));
        await harness.InitializeAsync();

        var marker = MarkClient(harness.Client);
        var email = NewEmail();
        await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);

        // Five strangers from one address: each email is new, so the per-email limit never refuses them.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.OK, (await harness.PostLoginAsync(NewEmail(), "Wrong-password-1A!")).StatusCode);
        }

        // The control: a known account's failures are not deduplicated, each one is its own row.
        Assert.Equal(HttpStatusCode.OK, (await harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);

        var rows = (await RowsAsync(harness, "global_entries", marker)).Where(r => r.Action == "login_failed").ToList();
        var unknown = Assert.Single(rows, r => r.UserId is null);
        AssertReason(unknown, "identity.invalid_credentials");
        AssertClean(unknown, "Wrong-password-1A!");
        Assert.Equal(2, rows.Count(r => r.UserId is not null));
    }

    [Fact]
    public async Task A_refresh_storm_writes_nothing_for_the_requests_the_limiter_refuses()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__Refresh__PermitLimit"] = "2",
        }, services => services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(ClientAddress)));
        await harness.InitializeAsync();

        var marker = MarkClient(harness.Client);
        var email = NewEmail();
        await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);
        await harness.LoginAsync(email);

        var first = await PkceRefreshTokenAsync(harness, harness.Client);
        var second = await RefreshOkAsync(harness, first);
        var third = await RefreshOkAsync(harness, second);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await harness.RefreshAsync(third)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await harness.RefreshAsync(third)).StatusCode);

        var rows = await RowsAsync(harness, "entries", marker);
        Assert.Equal(1, rows.Count(r => r.Action == "token_refresh"));
        Assert.DoesNotContain(rows, r => r.Action == "refresh_denied");
    }

    [Fact]
    public async Task Global_rows_never_appear_in_the_company_trail()
    {
        var marker = MarkClient(_harness.Client);
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);

        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);
        Assert.NotEmpty(await RowsAsync(_harness, "global_entries", marker));

        var entries = (await _harness.Client.GetFromJsonAsync<JsonElement>("/api/audit/entries?entityType=identity.session", Ct)).GetProperty("items");
        Assert.Contains(entries.EnumerateArray(), e => e.GetProperty("action").GetString() == "login");
        Assert.DoesNotContain(entries.EnumerateArray(), e => e.GetProperty("action").GetString() == "login_failed");
    }

    [Fact]
    public async Task A_failed_security_event_write_fails_the_request()
    {
        await using var harness = new BffHarness(postgres, configureServices: services =>
        {
            services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(ClientAddress));
            services.AddScoped<IAuditTrail>(sp => new SwitchableAuditTrail(_auditFail, ActivatorUtilities.CreateInstance<AuditTrail>(sp)));
        });
        await harness.InitializeAsync();

        var email = NewEmail();
        await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);
        await harness.LoginAsync(email);

        _auditFail.Fail = true;
        Assert.Equal(HttpStatusCode.InternalServerError, (await harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);
        var code = await harness.AuthorizationCodeAsync(harness.Client, "openid email profile offline_access");
        Assert.Equal(HttpStatusCode.InternalServerError, (await harness.RedeemAsync(code)).StatusCode);

        // The control: once the trail accepts writes again, both go through.
        _auditFail.Fail = false;
        Assert.Equal(HttpStatusCode.OK, (await harness.PostLoginAsync(email, "Wrong-password-1A!")).StatusCode);
        var control = await harness.AuthorizationCodeAsync(harness.Client, "openid email profile offline_access");
        Assert.Equal(HttpStatusCode.OK, (await harness.RedeemAsync(control)).StatusCode);
    }

    [Fact]
    public async Task A_failed_logout_audit_write_still_signs_the_user_out()
    {
        await using var harness = new BffHarness(postgres, configureServices: services =>
        {
            services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(ClientAddress));
            services.AddScoped<IAuditTrail>(sp => new SwitchableAuditTrail(_auditFail, ActivatorUtilities.CreateInstance<AuditTrail>(sp)));
        });
        await harness.InitializeAsync();

        var email = NewEmail();
        await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);
        await harness.LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await harness.Client.GetAsync("/bff/user", Ct)).StatusCode);

        _auditFail.Fail = true;
        var logout = await harness.Client.PostAsync(
            "/bff/logout",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = await harness.XsrfTokenAsync() }),
            Ct);

        // Logout fails open: the trail is down, but the session still ends and the host's cookie is cleared.
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Contains(
            logout.Headers.GetValues("Set-Cookie"),
            cookie => cookie.StartsWith(ErpCore.Api.Bff.BffAuthentication.DevelopmentSessionCookie + "=", StringComparison.Ordinal)
                && cookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
        _auditFail.Fail = false;
        Assert.Equal(HttpStatusCode.Unauthorized, (await harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
    }

    private static string NewEmail() => $"session-{Guid.NewGuid():N}@example.com";

    /// <summary>A unique user agent, so a test finds exactly the rows its own requests wrote.</summary>
    private static string MarkClient(HttpClient client)
    {
        var marker = $"session-audit-{Guid.NewGuid():N}";
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.ParseAdd(marker);
        return marker;
    }

    private sealed record SessionRow(Guid? TenantId, Guid? UserId, string Action, string Changes);

    private static async Task<List<SessionRow>> RowsAsync(BffHarness harness, string table, string marker)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(harness.OwnerConnectionString, Ct);
        await using var command = owner.CreateCommand();
        command.CommandText = table == "entries"
            ? "SELECT tenant_id, user_id, action, changes::text FROM audit.entries WHERE changes @> @filter::jsonb ORDER BY occurred_at, id"
            : "SELECT NULL::uuid, user_id, action, changes::text FROM audit.global_entries WHERE changes @> @filter::jsonb ORDER BY occurred_at, id";
        command.Parameters.AddWithValue("filter", JsonSerializer.Serialize(new[] { new { field = "userAgent", @new = marker } }));
        return await ReadRowsAsync(command);
    }

    private static async Task<long> CountAsync(BffHarness harness, string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(harness.OwnerConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    private static async Task<List<SessionRow>> RowsByActorAsync(BffHarness harness, string table, Guid userId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(harness.OwnerConnectionString, Ct);
        await using var command = owner.CreateCommand();
        command.CommandText = table == "entries"
            ? "SELECT tenant_id, user_id, action, changes::text FROM audit.entries WHERE user_id = @userId AND entity_type IN ('identity.session', 'identity.account') ORDER BY occurred_at, id"
            : "SELECT NULL::uuid, user_id, action, changes::text FROM audit.global_entries WHERE user_id = @userId AND entity_type IN ('identity.session', 'identity.account') ORDER BY occurred_at, id";
        command.Parameters.AddWithValue("userId", userId);
        return await ReadRowsAsync(command);
    }

    private static async Task<List<SessionRow>> ReadRowsAsync(NpgsqlCommand command)
    {
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new List<SessionRow>();
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(new SessionRow(
                reader.IsDBNull(0) ? null : reader.GetGuid(0),
                reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3)));
        }

        return rows;
    }

    private static async Task<Guid> UserIdAsync(BffHarness harness, string email)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(harness.OwnerConnectionString, Ct);
        await using var command = owner.CreateCommand();
        command.CommandText = "SELECT id FROM identity.\"AspNetUsers\" WHERE email = @email";
        command.Parameters.AddWithValue("email", email);
        return (Guid)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<string> PkceRefreshTokenAsync(BffHarness harness, HttpClient browser)
    {
        var code = await harness.AuthorizationCodeAsync(browser, "openid email profile offline_access");
        var tokens = await harness.RedeemAsync(code);
        Assert.Equal(HttpStatusCode.OK, tokens.StatusCode);
        return BffHarness.Json(await tokens.Content.ReadAsStringAsync(Ct)).GetProperty("refresh_token").GetString()!;
    }

    private static async Task<string> RefreshOkAsync(BffHarness harness, string refreshToken)
    {
        var response = await harness.RefreshAsync(refreshToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return BffHarness.Json(await response.Content.ReadAsStringAsync(Ct)).GetProperty("refresh_token").GetString()!;
    }

    private static SessionRow SingleAction(List<SessionRow> rows, string action) => Assert.Single(rows, r => r.Action == action);

    private static string? FieldOf(SessionRow row, string name)
    {
        using var changes = JsonDocument.Parse(row.Changes);
        return Field(changes.RootElement.EnumerateArray().ToList(), name);
    }

    private static string? ReasonOf(SessionRow row) => FieldOf(row, "reason");

    private static void AssertReason(SessionRow row, string reason) => Assert.Equal(reason, ReasonOf(row));

    private static string? Field(List<JsonElement> fields, string name) =>
        fields.Single(f => f.GetProperty("field").GetString() == name).GetProperty("new").GetString();

    /// <summary>The row's shape: the fixed field set, no old value, the raw address, and none of the secrets it must never carry.</summary>
    private static void AssertClean(SessionRow row, params string[] secrets)
    {
        using var changes = JsonDocument.Parse(row.Changes);
        var fields = changes.RootElement.EnumerateArray().ToList();
        var names = fields.Select(f => f.GetProperty("field").GetString()!).ToList();
        Assert.Contains("ip", names);
        Assert.Contains("userAgent", names);
        Assert.All(names, name => Assert.Contains(name, AllowedFields));
        Assert.All(fields, f => Assert.Equal(JsonValueKind.Null, f.GetProperty("old").ValueKind));
        Assert.Equal(ClientAddress.ToString(), Field(fields, "ip"));
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, row.Changes, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The test server has no remote address; every request (the backchannel's too) comes from this one.</summary>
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

    private sealed class AuditFailSwitch
    {
        public bool Fail { get; set; }
    }

    /// <summary>An audit trail a test can break: with the switch set it refuses to write, like a full disk would.</summary>
    private sealed class SwitchableAuditTrail(AuditFailSwitch fail, IAuditTrail inner) : IAuditTrail
    {
        public Task RecordAsync(string entityType, string action, string details, CancellationToken cancellationToken) =>
            fail.Fail ? throw new InvalidOperationException("the audit trail is unavailable") : inner.RecordAsync(entityType, action, details, cancellationToken);

        public Task RecordAsync(string entityType, string action, string details, Guid? actorUserId, TenantId? tenant, CancellationToken cancellationToken) =>
            fail.Fail ? throw new InvalidOperationException("the audit trail is unavailable") : inner.RecordAsync(entityType, action, details, actorUserId, tenant, cancellationToken);
    }
}
