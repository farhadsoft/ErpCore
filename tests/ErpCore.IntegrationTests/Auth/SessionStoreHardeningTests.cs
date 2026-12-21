using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using ErpCore.Api.Bff;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The session store's hardening (GH #6, Security T78-03 to T78-13, Addendum C): bad cookies write nothing, an unreadable ticket is
/// kept, a renewal never goes back to an older token, a user's sessions are capped, the sweep works in batches, and no log line
/// holds a session id, a key, a token or an address.
/// </summary>
public sealed partial class SessionStoreTests
{
    private static readonly string[] AdminRole = ["Admin"];

    // ---- T78-03: an old, forged or id-less cookie never authenticates ----

    [Fact]
    public async Task A_pre_upgrade_cookie_without_a_session_id_is_refused()
    {
        var (_, login) = await SignedInAsync();
        var full = await StoredTicketAsync(SessionIdOf(LastCookie(login)));
        Assert.NotNull(full.Properties.GetTokenValue("refresh_token"));

        // What the cookie held before the store: the whole ticket, principal and refresh token, under the same name and protector.
        var preUpgrade = BffFormat().Protect(new AuthenticationTicket(full.Principal, FreshProperties(full.Properties), AuthSchemes.Bff));

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(preUpgrade));
    }

    [Fact]
    public async Task A_cookie_naming_a_random_session_id_is_refused_and_writes_no_row()
    {
        var (email, _) = await SignedInAsync();
        var before = await AllRowsAsync();
        var forged = BffFormat().Protect(new AuthenticationTicket(
            SessionPrincipal(HostSessionCodec.NewId()),
            FreshProperties(new AuthenticationProperties()),
            AuthSchemes.Bff));

        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(forged));
        }

        Assert.Equal(before, await AllRowsAsync());
        Assert.Single(await RowIdsAsync(email));
    }

    [Fact]
    public async Task A_ticket_minted_by_another_cookie_scheme_is_refused_even_when_it_names_a_live_session()
    {
        var (_, login) = await SignedInAsync();
        var sessionId = SessionIdOf(LastCookie(login));
        var provider = _harness.Factory.Services.GetRequiredService<IDataProtectionProvider>();

        // The protector of ASP.NET Identity's own application cookie: same key ring, another scheme.
        var otherScheme = new TicketDataFormat(provider.CreateProtector(
            "Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware", "Identity.Application", "v2"));
        var cookie = otherScheme.Protect(new AuthenticationTicket(
            SessionPrincipal(sessionId),
            FreshProperties(new AuthenticationProperties()),
            "Identity.Application"));

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(cookie));
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(LastCookie(login)));
    }

    [Fact]
    public async Task Leftover_chunks_of_a_pre_upgrade_cookie_are_refused_and_a_new_sign_in_deletes_them()
    {
        var (_, login) = await SignedInAsync();
        var full = await StoredTicketAsync(SessionIdOf(LastCookie(login)));
        var preUpgrade = BffFormat().Protect(new AuthenticationTicket(full.Principal, FreshProperties(full.Properties), AuthSchemes.Bff));
        var half = preUpgrade.Length / 2;
        var chunked = $"{Cookie}=chunks-2; {Cookie}C1={preUpgrade[..half]}; {Cookie}C2={preUpgrade[half..]}";

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithHeaderAsync(chunked));

        // The scheme's cookie manager, on a sign-in whose request still carries the chunks: the small new cookie replaces them.
        var options = _harness.Factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthSchemes.Bff);
        var context = new DefaultHttpContext();
        context.Request.Headers.Cookie = chunked;
        options.CookieManager.AppendResponseCookie(context, Cookie, "small-new-cookie", options.Cookie.Build(context));
        var written = context.Response.Headers.SetCookie.Select(value => value ?? string.Empty).ToList();
        Assert.Contains(written, value => value.StartsWith($"{Cookie}=small-new-cookie", StringComparison.Ordinal));
        Assert.Contains(written, value => value.StartsWith($"{Cookie}C1=;", StringComparison.Ordinal));
        Assert.Contains(written, value => value.StartsWith($"{Cookie}C2=;", StringComparison.Ordinal));
    }

    // ---- T78-04: the id and the row key ----

    [Fact]
    public async Task The_row_is_found_by_the_hash_of_the_session_id_and_never_by_the_id_itself()
    {
        var (_, login) = await SignedInAsync();
        var sessionId = SessionIdOf(LastCookie(login));

        await using var owner = await OwnerAsync();
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM identity.bff_sessions WHERE id = '{HostSessionCodec.Hash(sessionId)}'", Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM identity.bff_sessions WHERE id = '{sessionId}'", Ct));
    }

    // ---- T78-05: fixation and rotation ----

    [Fact]
    public async Task Signing_in_twice_in_one_browser_gives_a_new_id_and_ends_the_older_session()
    {
        var email = await NewConfirmedUserAsync();
        var firstCookie = LastCookie(await _harness.LoginAsync(email));
        var first = SessionIdOf(firstCookie);
        var secondCookie = LastCookie(await _harness.LoginAsync(email));
        var second = SessionIdOf(secondCookie);

        // T78-05 and session fixation: the cookie handler alone would renew the id the browser already held.
        Assert.NotEqual(first, second);
        var rows = await RowIdsAsync(email);
        Assert.Contains(HostSessionCodec.Hash(second), rows);
        Assert.Equal([HostSessionCodec.Hash(second)], rows);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(firstCookie));
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(secondCookie));
    }

    [Fact]
    public async Task A_role_change_applies_to_the_same_session_without_a_new_session_id()
    {
        var admin = $"admin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Rolechange Co");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var memberEmail = $"member-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(memberEmail, ["Sales"])).StatusCode);
        using var member = _harness.NewBrowser();
        await _harness.AcceptInvitationAsync(member, memberEmail);
        var memberCookie = LastCookie(await BffHarness.LoginAsync(member, memberEmail));
        var sessionId = SessionIdOf(memberCookie);
        var before = await PermissionsWithAsync(memberCookie);
        Assert.DoesNotContain("identity.members.read", before);

        var members = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        var membershipId = members.EnumerateArray()
            .Single(m => m.GetProperty("email").GetString() == memberEmail).GetProperty("membershipId").GetGuid();
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _harness.PutJsonAsync($"/api/identity/members/{membershipId}/roles", new { roles = AdminRole })).StatusCode);

        // The same cookie, so the same session id and row: permissions are read live, not from the ticket.
        var after = await PermissionsWithAsync(memberCookie);
        Assert.Contains("*", after);
        Assert.Equal(sessionId, SessionIdOf(memberCookie));
        Assert.Contains(HostSessionCodec.Hash(sessionId), await RowIdsAsync(memberEmail));
    }

    // ---- T78-06: cookie flags ----

    [Fact]
    public async Task The_session_cookie_is_http_only_secure_same_site_strict_on_the_root_path_without_a_domain()
    {
        var (_, login) = await SignedInAsync();
        var header = SessionCookieHeaders(login).Last(value => !value.StartsWith(Cookie + "=;", StringComparison.Ordinal));
        var attributes = header.Split(';').Skip(1).Select(part => part.Trim().ToLowerInvariant()).ToList();

        Assert.StartsWith(Cookie + "=", header, StringComparison.Ordinal);
        Assert.Contains("httponly", attributes);
        Assert.Contains("secure", attributes);
        Assert.Contains("samesite=strict", attributes);
        Assert.Contains("path=/", attributes);
        Assert.DoesNotContain(attributes, attribute => attribute.StartsWith("domain=", StringComparison.Ordinal));
    }

    // ---- T78-07 (b): replay after a refused refresh ----

    [Fact]
    public async Task A_refused_refresh_ends_the_session_its_row_is_gone_and_a_replayed_copy_is_refused()
    {
        var (email, login) = await SignedInAsync();
        var copy = LastCookie(login);

        // Someone else redeems the session's refresh token first; with no reuse leeway, the host's own refresh is then refused.
        Assert.Equal(HttpStatusCode.OK, (await _harness.RefreshAsBffAsync(_harness.HostRefreshToken())).StatusCode);
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(copy));
        Assert.Empty(await RowIdsAsync(email));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(copy));
    }

    // ---- T78-09: renewal updates only, and never goes back ----

    [Fact]
    public async Task Renewing_a_session_whose_row_was_deleted_creates_no_row()
    {
        var (email, login) = await SignedInAsync();
        var sessionId = SessionIdOf(LastCookie(login));
        var store = AppStore();
        var ticket = await StoredTicketAsync(sessionId);

        await store.RemoveAsync(sessionId, Ct);
        await store.RenewAsync(sessionId, ticket, Ct);

        Assert.Empty(await RowIdsAsync(email));
    }

    [Fact]
    public async Task A_renewal_with_an_older_token_never_replaces_a_newer_one()
    {
        var (_, login) = await SignedInAsync();
        var sessionId = SessionIdOf(LastCookie(login));
        var store = AppStore();
        var ticket = await StoredTicketAsync(sessionId);
        var now = _harness.Clock.UtcNow;

        await store.RenewAsync(sessionId, WithTokens(ticket, now.AddMinutes(30), "newer-refresh-token"), Ct);
        await store.RenewAsync(sessionId, WithTokens(ticket, now.AddMinutes(15), "older-refresh-token"), Ct);

        Assert.Equal("newer-refresh-token", (await StoredTicketAsync(sessionId)).Properties.GetTokenValue("refresh_token"));

        // The same expiry again (a sliding renewal after the refresh) still writes.
        await store.RenewAsync(sessionId, WithTokens(ticket, now.AddMinutes(30), "same-expiry-refresh-token"), Ct);
        Assert.Equal("same-expiry-refresh-token", (await StoredTicketAsync(sessionId)).Properties.GetTokenValue("refresh_token"));
    }

    [Fact]
    public async Task Twenty_parallel_requests_around_one_refresh_all_answer_200_and_the_row_keeps_the_latest_token()
    {
        var (email, login) = await SignedInAsync();
        var cookie = LastCookie(login);
        var sessionId = SessionIdOf(cookie);
        var first = _harness.HostRefreshToken();
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));

        var watch = Stopwatch.StartNew();
        var statuses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => StatusWithAsync(cookie)));
        watch.Stop();

        Assert.All(statuses, status => Assert.Equal(HttpStatusCode.OK, status));
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(1), $"20 parallel requests took {watch.Elapsed}");
        Assert.NotEqual(first, _harness.HostRefreshToken());
        Assert.Equal(_harness.HostRefreshToken(), (await StoredTicketAsync(sessionId)).Properties.GetTokenValue("refresh_token"));
        Assert.Single(await RowIdsAsync(email));

        // And the stored token is the one the token server still honours.
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(cookie));
    }

    // ---- T78-10: bad cookies write nothing; an unreadable ticket is kept; a database fault is not a 401 ----

    [Fact]
    public async Task A_session_id_without_a_row_writes_nothing_and_no_session_id_sends_no_query()
    {
        var (email, login) = await SignedInAsync();
        var (store, commands, services) = CountingStore(postgres.AppConnectionString);
        await using var _ = services;

        for (var attempt = 0; attempt < 50; attempt++)
        {
            Assert.Null(await store.RetrieveAsync(HostSessionCodec.NewId(), Ct));
        }

        Assert.Equal(0, commands.Writes);
        Assert.Equal(50, commands.Count("SELECT"));

        var queries = commands.All;
        Assert.Null(await store.RetrieveAsync(string.Empty, Ct));
        Assert.Equal(queries, commands.All);

        // A live row this store's key ring cannot open: still no write, the row stays.
        var (foreignStore, foreignCommands, foreignServices) = CountingStore(postgres.AppConnectionString, new EphemeralDataProtectionProvider());
        await using var __ = foreignServices;
        Assert.Null(await foreignStore.RetrieveAsync(SessionIdOf(LastCookie(login)), Ct));
        Assert.Equal(0, foreignCommands.Writes);
        Assert.Single(await RowIdsAsync(email));
    }

    [Fact]
    public async Task A_database_fault_reaches_the_caller_and_is_never_read_as_no_session()
    {
        var unreachable = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2;Pooling=false";
        var (store, _, services) = CountingStore(unreachable);
        await using var _ = services;

        await Assert.ThrowsAnyAsync<Exception>(() => store.RetrieveAsync(HostSessionCodec.NewId(), Ct));
    }

    // ---- T78-11: per-user cap, batched sweep, size limit ----

    [Fact]
    public async Task The_twenty_first_session_of_a_user_ends_their_oldest_and_leaves_other_users_alone()
    {
        var (email, login) = await SignedInAsync();
        var firstId = SessionIdOf(LastCookie(login));
        var store = AppStore();
        var ticket = await StoredTicketAsync(firstId);
        var otherEmail = await NewConfirmedUserAsync();
        using var otherBrowser = _harness.NewBrowser();
        await BffHarness.LoginAsync(otherBrowser, otherEmail);
        var otherRows = await RowIdsAsync(otherEmail);
        Assert.Single(otherRows);

        for (var session = 2; session <= HostSessionStore.MaxSessionsPerUser + 1; session++)
        {
            _harness.Clock.Advance(TimeSpan.FromSeconds(1));
            await store.StoreAsync(ticket, Ct);
        }

        var rows = await RowIdsAsync(email);
        Assert.Equal(HostSessionStore.MaxSessionsPerUser, rows.Count);
        Assert.DoesNotContain(HostSessionCodec.Hash(firstId), rows);
        Assert.Equal(otherRows, await RowIdsAsync(otherEmail));
    }

    [Fact]
    public async Task The_cap_holds_under_ten_parallel_sign_ins()
    {
        var (email, login) = await SignedInAsync();
        var store = AppStore();
        var ticket = await StoredTicketAsync(SessionIdOf(LastCookie(login)));
        for (var session = 2; session <= 15; session++)
        {
            _harness.Clock.Advance(TimeSpan.FromSeconds(1));
            await store.StoreAsync(ticket, Ct);
        }

        _harness.Clock.Advance(TimeSpan.FromSeconds(1));
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => store.StoreAsync(ticket, Ct)));

        Assert.Equal(HostSessionStore.MaxSessionsPerUser, (await RowIdsAsync(email)).Count);
    }

    [Fact]
    public async Task A_ticket_over_16_KB_is_refused_and_no_row_is_written()
    {
        var (email, login) = await SignedInAsync();
        var ticket = await StoredTicketAsync(SessionIdOf(LastCookie(login)));
        var bomb = new ClaimsIdentity(ticket.Principal.Claims, ticket.Principal.Identity?.AuthenticationType);
        bomb.AddClaim(new Claim("bomb", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16 * 1024))));
        var before = await RowIdsAsync(email);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AppStore().StoreAsync(new AuthenticationTicket(new ClaimsPrincipal(bomb), ticket.Properties, ticket.AuthenticationScheme), Ct));

        Assert.Equal(before, await RowIdsAsync(email));
    }

    [Fact]
    public async Task The_sweep_deletes_at_most_one_batch_per_statement_and_loops_until_none_is_left()
    {
        var (email, _) = await SignedInAsync();
        var userId = await UserIdAsync(email);
        var now = _harness.Clock.UtcNow;
        for (var row = 1; row <= 5; row++)
        {
            await InsertRowAsync($"batch-expired-{row}", userId, now.AddHours(-row));
        }

        await InsertRowAsync("batch-live", userId, now.AddHours(1));

        Assert.Equal(2, await AppStore().DeleteExpiredBatchAsync(2, Ct));

        var (store, commands, services) = CountingStore(postgres.AppConnectionString);
        await using var _ = services;
        var deleted = await store.DeleteExpiredAsync(2, Ct);

        Assert.True(deleted >= 3, $"the sweep deleted {deleted} rows");
        Assert.Equal((deleted / 2) + 1, commands.Count("DELETE"));
        var rows = await RowIdsAsync(email);
        Assert.DoesNotContain(rows, row => row.StartsWith("batch-expired-", StringComparison.Ordinal));
        Assert.Contains("batch-live", rows);
    }

    // ---- T78-12 and N78-A: user and company are written once, at creation; the grants are exactly ReadWrite ----

    [Fact]
    public async Task A_renewal_whose_ticket_names_another_company_changes_nothing()
    {
        var (email, login) = await SignedInAsync();
        var sessionId = SessionIdOf(LastCookie(login));
        var rowId = HostSessionCodec.Hash(sessionId);
        var ticket = await StoredTicketAsync(sessionId);
        var before = await TicketBytesAsync(rowId);
        await using var owner = await OwnerAsync();
        var columns = $"SELECT tenant_id::text || '|' || user_id::text FROM identity.bff_sessions WHERE id = '{rowId}'";
        var stored = await TestDatabase.StringsAsync(owner, columns, Ct);

        await AppStore().RenewAsync(sessionId, WithClaim(ticket, ErpClaims.TenantId, Guid.CreateVersion7().ToString()), Ct);

        Assert.Equal(before, await TicketBytesAsync(rowId));
        Assert.Equal(stored, await TestDatabase.StringsAsync(owner, columns, Ct));
        Assert.Equal([rowId], await RowIdsAsync(email));
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(LastCookie(login)));
    }

    [Fact]
    public async Task The_runtime_role_reads_writes_and_deletes_sessions_but_cannot_truncate_or_reference_them()
    {
        await using var app = new NpgsqlConnection(postgres.AppConnectionString);
        await app.OpenAsync(Ct);
        foreach (var (privilege, expected) in new[]
        {
            ("SELECT", true), ("INSERT", true), ("UPDATE", true), ("DELETE", true),
            ("TRUNCATE", false), ("REFERENCES", false), ("TRIGGER", false),
        })
        {
            await using var check = new NpgsqlCommand($"SELECT has_table_privilege(current_user, 'identity.bff_sessions', '{privilege}')", app);
            Assert.True(expected == (bool) (await check.ExecuteScalarAsync(Ct))!, $"{privilege} should be {expected}");
        }

        await using var truncate = new NpgsqlCommand("TRUNCATE identity.bff_sessions", app);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => truncate.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    // ---- T78-13: nothing secret or personal in logs or answers; user deletion takes the sessions ----

    [Fact]
    public async Task No_log_line_at_trace_holds_a_session_id_a_row_key_a_token_a_ticket_or_an_address_and_the_secret_categories_stay_at_information()
    {
        var email = await NewConfirmedUserAsync();
        var userId = await UserIdAsync(email);
        var sessionIds = new List<string>();

        // Sign-in and a refresh.
        sessionIds.Add(SessionIdOf(LastCookie(await _harness.LoginAsync(email))));
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);

        // An unreadable ticket.
        using var damaged = _harness.NewBrowser();
        var damagedCookie = LastCookie(await BffHarness.LoginAsync(damaged, email));
        sessionIds.Add(SessionIdOf(damagedCookie));
        var tickets = new List<byte[]> { await TicketBytesAsync(HostSessionCodec.Hash(sessionIds[0])), await TicketBytesAsync(HostSessionCodec.Hash(sessionIds[1])) };
        await WriteTicketAsync(HostSessionCodec.Hash(sessionIds[1]), [9, 9, 9, 9]);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(damagedCookie));

        // A logout.
        await LogOutAsync();

        // An expiry, then the sweep.
        using var expiring = _harness.NewBrowser();
        var expiringCookie = LastCookie(await BffHarness.LoginAsync(expiring, email));
        sessionIds.Add(SessionIdOf(expiringCookie));
        tickets.Add(await TicketBytesAsync(HostSessionCodec.Hash(sessionIds[2])));
        _harness.Clock.Advance(TimeSpan.FromHours(9));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(expiringCookie));
        await InsertRowAsync("trace-expired-row", userId, _harness.Clock.UtcNow.AddMinutes(-1));
        await _harness.Factory.Services.GetRequiredService<HostSessionStore>().DeleteExpiredAsync(Ct);

        // A member's sessions revoked by an administrator, then a password reset (GH #6, T78-13 b).
        var (adminEmail, adminTenant) = await NewCompanyAsync("trace-admin");
        using var admin = _harness.NewBrowser();
        await BffHarness.LoginAsync(admin, adminEmail);
        using var member = _harness.NewBrowser();
        sessionIds.Add(SessionIdOf(LastCookie(await BffHarness.LoginAsync(member, email))));
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, email, ["Sales"])).StatusCode);
        await AcceptOnInvitationsPageAsync(member);
        var switched = await BffHarness.SwitchAsync(member, adminTenant);
        Assert.Equal(HttpStatusCode.NoContent, switched.StatusCode);
        sessionIds.Add(SessionIdOf(LastCookie(switched)));
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(admin, await MembershipOfAsync(admin, email))).StatusCode);
        await ResetPasswordAsync(email);

        Assert.Equal(1, UnreadableWarnings());
        // The addresses are matched in any case and URL-encoded too (LogLeak.EmailForms); everything else exactly.
        var secrets = new List<(string What, string Value, StringComparison Comparison)>();
        secrets.AddRange(LogLeak.EmailForms(email).Select(form => ("an email address", form.Value, form.Comparison)));
        secrets.AddRange(LogLeak.EmailForms(adminEmail).Select(form => ("an email address", form.Value, form.Comparison)));
        secrets.AddRange(sessionIds.Select(id => ("a session id", id, StringComparison.Ordinal)));
        secrets.AddRange(sessionIds.Select(id => ("a row key", HostSessionCodec.Hash(id), StringComparison.Ordinal)));
        secrets.AddRange(tickets.Select(bytes => ("a stored ticket", Convert.ToBase64String(bytes)[..40], StringComparison.Ordinal)));
        foreach (var response in _harness.TokenResponses)
        {
            var json = BffHarness.Json(response);
            foreach (var name in new[] { "refresh_token", "access_token", "id_token" })
            {
                if (json.TryGetProperty(name, out var token) && token.GetString() is { Length: > 0 } value)
                {
                    secrets.Add((name, value, StringComparison.Ordinal));
                }
            }
        }

        Assert.Contains(_logs.Lines, line => line.Level == LogLevel.Trace);
        // OpenIddict's server and Data Protection write secrets below Information, so the host holds them at Information even though
        // this capture asks for Trace (GH #6, F2): no line of theirs is below it, and no line at all holds a secret.
        var pinned = _logs.Lines
            .Where(line => line.Level < LogLevel.Information && SecretLogCategories.IsPinned(line.Category))
            .Select(line => $"{line.Category} [{line.Level}]")
            .Distinct()
            .ToList();
        Assert.True(pinned.Count == 0, "pinned categories logged below Information:\n" + string.Join("\n", pinned.Take(20)));
        var leaks = _logs.Lines
            .SelectMany(line => secrets
                .Select(secret => (secret.What, at: LogLeak.Find(line.Text, secret.Value, secret.Comparison)))
                .Where(hit => hit.at is not null)
                .Select(hit => $"{line.Category} [{line.Level}] {hit.What}: {hit.at}"))
            .Concat(_logs.Lines
                .Select(line => (line, at: LogLeak.FindJwt(line.Text)))
                .Where(hit => hit.at is not null)
                .Select(hit => $"{hit.line.Category} [{hit.line.Level}] a JWT: {hit.at}"))
            .Distinct()
            .ToList();
        Assert.True(leaks.Count == 0, "log lines hold secrets:\n" + string.Join("\n", leaks.Take(20)));
    }

    [Fact]
    public async Task A_refused_cookie_gets_a_generic_401_without_exception_text()
    {
        var (_, login) = await SignedInAsync();
        var copy = LastCookie(login);
        var sessionId = SessionIdOf(copy);
        await WriteTicketAsync(HostSessionCodec.Hash(sessionId), [1, 2, 3]);

        var (status, body) = await ResponseWithAsync(copy);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        foreach (var forbidden in new[] { "Exception", "Cryptographic", "   at ", "StackTrace", sessionId, HostSessionCodec.Hash(sessionId) })
        {
            Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Deleting_a_user_deletes_their_sessions()
    {
        var (email, _) = await SignedInAsync();
        var bare = Guid.NewGuid();
        var bareEmail = $"bare-{bare:N}@example.com";
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(owner, $"CREATE TEMP TABLE bare_user AS SELECT * FROM identity.\"AspNetUsers\" WHERE email = '{email}'", Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE bare_user SET id = '{bare}', email = '{bareEmail}', normalized_email = upper('{bareEmail}'), user_name = '{bareEmail}', normalized_user_name = upper('{bareEmail}')",
            Ct);
        await TestDatabase.ExecuteAsync(owner, "INSERT INTO identity.\"AspNetUsers\" SELECT * FROM bare_user", Ct);
        await InsertRowAsync("cascade-row", bare, _harness.Clock.UtcNow.AddHours(1));
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM identity.bff_sessions WHERE user_id = '{bare}'", Ct));

        await TestDatabase.ExecuteAsync(owner, $"DELETE FROM identity.\"AspNetUsers\" WHERE id = '{bare}'", Ct);

        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM identity.bff_sessions WHERE user_id = '{bare}'", Ct));
    }

    // ---- helpers ----

    private async Task LogOutAsync()
    {
        var logout = await _harness.Client.PostAsync(
            "/bff/logout",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = await _harness.XsrfTokenAsync() }),
            Ct);
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
    }

    private HostSessionStore AppStore() => _harness.Factory.Services.GetRequiredService<HostSessionStore>();

    private async Task<AuthenticationTicket> StoredTicketAsync(string sessionId)
    {
        var ticket = await AppStore().RetrieveAsync(sessionId, Ct);
        Assert.NotNull(ticket);
        return ticket;
    }

    private ISecureDataFormat<AuthenticationTicket> BffFormat() =>
        _harness.Factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthSchemes.Bff).TicketDataFormat;

    /// <summary>What the cookie handler puts in a store-backed cookie: only the session id claim.</summary>
    private static ClaimsPrincipal SessionPrincipal(string sessionId) =>
        new(new ClaimsIdentity([new Claim(SessionIdClaim, sessionId)], AuthSchemes.Bff));

    /// <summary>Properties valid by the cookie handler's own (system) clock.</summary>
    private static AuthenticationProperties FreshProperties(AuthenticationProperties source)
    {
        var properties = source.Clone();
        properties.IssuedUtc = DateTimeOffset.UtcNow;
        properties.ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8);
        return properties;
    }

    /// <summary>The same ticket with one claim type replaced by <paramref name="value"/>.</summary>
    private static AuthenticationTicket WithClaim(AuthenticationTicket ticket, string type, string value) => new(
        new ClaimsPrincipal(new ClaimsIdentity(
            ticket.Principal.Claims.Where(claim => claim.Type != type).Append(new Claim(type, value)),
            ticket.Principal.Identity?.AuthenticationType)),
        ticket.Properties,
        ticket.AuthenticationScheme);

    private static AuthenticationTicket WithTokens(AuthenticationTicket ticket, DateTimeOffset accessTokenExpiresAt, string refreshToken)
    {
        var properties = ticket.Properties.Clone();
        Assert.True(properties.UpdateTokenValue("expires_at", accessTokenExpiresAt.ToString("o", CultureInfo.InvariantCulture)));
        Assert.True(properties.UpdateTokenValue("refresh_token", refreshToken));
        return new AuthenticationTicket(ticket.Principal, properties, ticket.AuthenticationScheme);
    }

    /// <summary>A store of its own on <paramref name="connectionString"/>, whose context records every command it sends.</summary>
    private (HostSessionStore Store, SessionCommandCounter Commands, ServiceProvider Services) CountingStore(
        string connectionString,
        IDataProtectionProvider? protection = null)
    {
        var commands = new SessionCommandCounter();
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        options.UseErpPostgres(connectionString, typeof(IdentityDbContext));
        options.AddInterceptors(commands);
        var services = new ServiceCollection().AddScoped(_ => new IdentityDbContext(options.Options)).BuildServiceProvider();
        var store = new HostSessionStore(
            services.GetRequiredService<IServiceScopeFactory>(),
            protection ?? _harness.Factory.Services.GetRequiredService<IDataProtectionProvider>(),
            _harness.Clock,
            NullLogger<HostSessionStore>.Instance);
        return (store, commands, services);
    }

    private async Task<List<string>> AllRowsAsync()
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(owner, "SELECT id FROM identity.bff_sessions ORDER BY id", Ct);
    }

    private async Task<HttpStatusCode> StatusWithHeaderAsync(string cookieHeader)
    {
        using var client = RawClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/bff/user");
        request.Headers.Add("Cookie", cookieHeader);
        using var response = await client.SendAsync(request, Ct);
        return response.StatusCode;
    }

    private async Task<(HttpStatusCode Status, string Body)> ResponseWithAsync(string cookie)
    {
        using var client = RawClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/bff/user");
        request.Headers.Add("Cookie", $"{Cookie}={cookie}");
        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<List<string>> PermissionsWithAsync(string cookie)
    {
        var (status, body) = await ResponseWithAsync(cookie);
        Assert.Equal(HttpStatusCode.OK, status);
        using var json = JsonDocument.Parse(body);
        return [.. json.RootElement.GetProperty("permissions").EnumerateArray().Select(value => value.GetString() ?? string.Empty)];
    }

    private HttpClient RawClient() => _harness.Factory.CreateClient(new()
    {
        BaseAddress = new Uri(BffHarness.PublicOrigin),
        AllowAutoRedirect = false,
        HandleCookies = false,
    });
}
