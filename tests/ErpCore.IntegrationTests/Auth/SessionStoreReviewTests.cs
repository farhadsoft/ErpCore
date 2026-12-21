using System.Net;
using System.Security.Claims;
using System.Text.Json;
using ErpCore.Api.Bff;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Api;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The session store after Security's review of PR 1 (GH #6, Addendum D): a sign-in over a live cookie always starts a new session
/// (N78-A), a row whose user or company columns disagree with its ticket signs nobody in (N78-B), a renewal is one statement that
/// survives a parallel delete (N78-C), and a request with the cookie costs one read and fails closed and generic (N78-D).
/// </summary>
public sealed partial class SessionStoreTests
{
    // ---- D1 (N78-A): a sign-in never inherits the session id the browser already holds ----

    [Fact]
    public async Task Signing_in_as_another_user_over_a_live_cookie_starts_a_new_session_and_ends_the_first()
    {
        var (emailA, loginA) = await SignedInAsync();
        var cookieA = LastCookie(loginA);
        var emailB = await NewConfirmedUserAsync();

        // The same browser, still holding A's session cookie, but not the token server's own sign-in, so B is asked for a password.
        var jar = new CookieContainer();
        jar.Add(new Uri(BffHarness.PublicOrigin), new System.Net.Cookie(Cookie, cookieA));
        using var browser = _harness.Factory.CreateDefaultClient(new Uri(BffHarness.PublicOrigin), new CookieContainerHandler(jar));
        var cookieB = LastCookie(await BffHarness.LoginAsync(browser, emailB));

        Assert.NotEqual(SessionIdOf(cookieA), SessionIdOf(cookieB));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(cookieA));
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(cookieB));
        Assert.Empty(await RowIdsAsync(emailA));
        Assert.Equal([HostSessionCodec.Hash(SessionIdOf(cookieB))], await RowIdsAsync(emailB));
        await using var owner = await OwnerAsync();
        Assert.Equal(
            [(await UserIdAsync(emailB)).ToString()],
            await TestDatabase.StringsAsync(owner, $"SELECT user_id::text FROM identity.bff_sessions WHERE id = '{HostSessionCodec.Hash(SessionIdOf(cookieB))}'", Ct));
    }

    [Fact]
    public async Task A_renewal_whose_ticket_names_another_user_changes_nothing()
    {
        var (email, login) = await SignedInAsync();
        var sessionId = SessionIdOf(LastCookie(login));
        var rowId = HostSessionCodec.Hash(sessionId);
        var ticket = await StoredTicketAsync(sessionId);
        var before = await TicketBytesAsync(rowId);
        var other = await UserIdAsync(await NewConfirmedUserAsync());

        await AppStore().RenewAsync(sessionId, WithClaim(ticket, ErpClaims.Subject, other.ToString()), Ct);

        Assert.Equal(before, await TicketBytesAsync(rowId));
        Assert.Equal([rowId], await RowIdsAsync(email));
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(LastCookie(login)));
    }

    // ---- D2 (N78-B): the row's filter columns must name the ticket's own user and company ----

    [Fact]
    public async Task A_row_whose_user_was_changed_in_the_database_signs_nobody_in_is_kept_and_warned_once_a_minute()
    {
        var (email, login) = await SignedInAsync();
        var cookie = LastCookie(login);
        var rowId = HostSessionCodec.Hash(SessionIdOf(cookie));
        var otherEmail = await NewConfirmedUserAsync();
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE identity.bff_sessions SET user_id = '{await UserIdAsync(otherEmail)}' WHERE id = '{rowId}'",
                Ct);
        }

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(cookie));
        }

        Assert.Empty(await RowIdsAsync(email));
        Assert.Contains(rowId, await RowIdsAsync(otherEmail));
        Assert.Equal(1, UnreadableWarnings());
    }

    [Fact]
    public async Task A_row_whose_company_was_changed_in_the_database_signs_nobody_in_is_kept_and_warned_once_a_minute()
    {
        var (email, login) = await SignedInAsync();
        var cookie = LastCookie(login);
        var rowId = HostSessionCodec.Hash(SessionIdOf(cookie));
        var other = await AddMembershipAsync(email, "Edited Co");
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE identity.bff_sessions SET tenant_id = '{other.Value}' WHERE id = '{rowId}'", Ct);
        }

        await AssertUnreadableIsKeptAndWarnedOnceAMinuteAsync(email, cookie, rowId);
    }

    // ---- D3 (N78-C): a renewal is one statement; a row deleted meanwhile stays deleted and nothing throws ----

    [Fact]
    public async Task A_row_deleted_while_a_renewal_runs_stays_deleted_and_the_renewal_does_not_throw()
    {
        var (email, login) = await SignedInAsync();
        var sessionId = SessionIdOf(LastCookie(login));
        var ticket = await StoredTicketAsync(sessionId);
        var (store, commands, services) = CountingStore(postgres.AppConnectionString);
        await using var _ = services;

        // A sign-out from another tab, right after the renewal's first statement on the table.
        var deleted = 0;
        commands.AfterNextSessionCommand = async () =>
        {
            await using var owner = await OwnerAsync();
            deleted = await TestDatabase.ExecuteAsync(owner, $"DELETE FROM identity.bff_sessions WHERE id = '{HostSessionCodec.Hash(sessionId)}'", Ct);
        };

        await store.RenewAsync(sessionId, WithTokens(ticket, _harness.Clock.UtcNow.AddMinutes(30), "renewed-refresh-token"), Ct);

        Assert.Equal(1, deleted);
        Assert.Empty(await RowIdsAsync(email));
        Assert.Equal(1, commands.Count("UPDATE"));
        Assert.Equal(0, commands.Count("SELECT"));
    }

    // ---- D4 (N78-D): one read per request with the cookie, none without; a database fault is a generic 500 ----

    [Fact]
    public async Task A_static_file_request_with_the_cookie_reads_one_session_row_and_without_it_none()
    {
        var (_, login) = await SignedInAsync();
        var cookie = LastCookie(login);
        using var client = _harness.Factory.CreateClient(new()
        {
            BaseAddress = new Uri(BffHarness.PublicOrigin),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        _appCommands.Clear();
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/assets/app.js"))
        {
            request.Headers.Add("Cookie", $"{Cookie}={cookie}");
            using var response = await client.SendAsync(request, Ct);
        }

        Assert.Equal(1, _appCommands.Count("SELECT"));
        Assert.Equal(0, _appCommands.Writes);

        _appCommands.Clear();
        using (var response = await client.GetAsync("/assets/app.js", Ct))
        {
            Assert.Equal(0, _appCommands.Count("SELECT"));
        }

        Assert.Equal(0, _appCommands.All);
    }

    [Fact]
    public async Task A_database_fault_while_reading_the_session_is_a_generic_500_problem_without_sql_or_ids()
    {
        const string Marker = "session-read-fault-marker-9c1e";
        var fault = new SessionCommandCounter { FailSessionReads = new NpgsqlException(Marker + " SELECT ... FROM identity.bff_sessions") };
        using var certificates = new IdentityCertificates();
        await using var factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory(), "Production", certificates)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                services.ConfigureDbContext<IdentityDbContext>(options => options.AddInterceptors(fault))));
        var format = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthSchemes.Bff).TicketDataFormat;
        var sessionId = HostSessionCodec.NewId();
        var cookie = format.Protect(new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(SessionIdClaim, sessionId)], AuthSchemes.Bff)),
            FreshProperties(new AuthenticationProperties()),
            AuthSchemes.Bff));
        using var client = factory.CreateClient(new()
        {
            BaseAddress = new Uri(BffHarness.PublicOrigin),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/bff/user");
        request.Headers.Add("Cookie", $"{BffAuthentication.SecureSessionCookie}={cookie}");

        using var response = await client.SendAsync(request, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);

        Assert.True(fault.Count("SELECT") >= 1, "the session row was never read, so no fault was raised");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using (var problem = JsonDocument.Parse(body))
        {
            Assert.Equal(500, problem.RootElement.GetProperty("status").GetInt32());
        }

        foreach (var secret in new[] { Marker, "SELECT", "bff_sessions", "Npgsql", sessionId, HostSessionCodec.Hash(sessionId), cookie })
        {
            Assert.DoesNotContain(secret, body, StringComparison.OrdinalIgnoreCase);
        }
    }
}
