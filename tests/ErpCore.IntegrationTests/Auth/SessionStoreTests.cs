using System.Net;
using System.Text;
using ErpCore.Api.Bff;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Identity.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The host's server-side session store end to end (GH #6): the browser holds a small cookie naming a random session id, the ticket
/// with the refresh token lives in <c>identity.bff_sessions</c> as ciphertext keyed by the id's SHA-256, and ending a session there
/// ends it on the next request, whatever copy of the cookie is replayed.
/// </summary>
public sealed partial class SessionStoreTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Cookie = BffAuthentication.DevelopmentSessionCookie;

    /// <summary>The claim the cookie handler puts in a store-backed cookie's ticket (CookieAuthenticationHandler.SessionIdClaim).</summary>
    private const string SessionIdClaim = "Microsoft.AspNetCore.Authentication.Cookies-SessionId";

    private BffHarness _harness = null!;

    /// <summary>Every log line of the host, at Trace, through its own filter rule (the console stays at its usual level).</summary>
    private readonly CapturingLoggerProvider _logs = new();

    /// <summary>Every command the host's own Identity context sends (Security N78-D: one read per request that carries the cookie).</summary>
    private readonly SessionCommandCounter _appCommands = new();

    /// <summary>Lets a test look at the store from inside a request.</summary>
    private readonly DuringRequest _duringRequest = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, configureServices: services => services
            .AddLogging(logging => logging
                .AddProvider(_logs)
                .AddFilter<CapturingLoggerProvider>(category: null, LogLevel.Trace))
            .ConfigureDbContext<IdentityDbContext>(options => options.AddInterceptors(_appCommands))
            .AddHttpContextAccessor()
            .AddSingleton<IClaimsTransformation>(_duringRequest));
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_cookie_is_small_holds_no_token_and_names_a_row_keyed_by_the_hash_of_its_session_id()
    {
        var (email, login) = await SignedInAsync();

        var headers = SessionCookieHeaders(login);
        var header = Assert.Single(headers);
        Assert.True(header.Length < 1024, $"the session cookie is {header.Length} characters");
        Assert.DoesNotContain(headers, value => value.StartsWith(Cookie + "C", StringComparison.Ordinal));

        var cookie = LastCookie(login);
        var sessionId = SessionIdOf(cookie);
        var refreshToken = _harness.HostRefreshToken();
        Assert.DoesNotContain(refreshToken, header, StringComparison.Ordinal);

        var rowId = Assert.Single(await RowIdsAsync(email));
        Assert.Equal(HostSessionCodec.Hash(sessionId), rowId);
        Assert.NotEqual(sessionId, rowId);
        Assert.NotEqual(cookie, rowId);
        Assert.DoesNotContain(sessionId, cookie, StringComparison.Ordinal);
        await using (var owner = await OwnerAsync())
        {
            Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM identity.bff_sessions WHERE id = '{sessionId}'", Ct));
        }

        var stored = await TicketBytesAsync(rowId);
        Assert.False(Contains(stored, Encoding.UTF8.GetBytes(refreshToken)), "the stored ticket holds the refresh token in clear");
    }

    [Fact]
    public async Task The_stored_ticket_opens_only_with_the_session_id_from_the_cookie_and_holds_no_access_or_id_token()
    {
        var (_, login) = await SignedInAsync();
        var sessionId = SessionIdOf(LastCookie(login));
        var bytes = await TicketBytesAsync(HostSessionCodec.Hash(sessionId));
        var provider = _harness.Factory.Services.GetRequiredService<IDataProtectionProvider>();

        Assert.Null(HostSessionCodec.TryUnprotect(provider.CreateProtector(HostSessionCodec.Purpose), bytes));
        Assert.Null(HostSessionCodec.TryUnprotect(HostSessionCodec.ProtectorFor(provider, HostSessionCodec.NewId()), bytes));
        var ticket = HostSessionCodec.TryUnprotect(HostSessionCodec.ProtectorFor(provider, sessionId), bytes);
        Assert.NotNull(ticket);
        Assert.Equal(_harness.HostRefreshToken(), ticket.Properties.GetTokenValue("refresh_token"));
        Assert.Null(ticket.Properties.GetTokenValue("access_token"));
        Assert.Null(ticket.Properties.GetTokenValue("id_token"));
    }

    [Fact]
    public async Task Logging_out_deletes_the_row_and_a_replayed_copy_of_the_cookie_is_refused()
    {
        var (email, login) = await SignedInAsync();
        var copy = LastCookie(login);
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(copy));

        await LogOutAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(copy));
        Assert.Empty(await RowIdsAsync(email));
    }

    [Fact]
    public async Task An_expired_session_is_refused_and_its_row_removed()
    {
        var (email, login) = await SignedInAsync();
        var copy = LastCookie(login);

        _harness.Clock.Advance(TimeSpan.FromHours(9));

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(copy));
        Assert.Empty(await RowIdsAsync(email));
    }

    [Fact]
    public async Task The_sweep_deletes_expired_rows_and_keeps_live_ones()
    {
        var (email, _) = await SignedInAsync();
        var userId = await UserIdAsync(email);
        var now = _harness.Clock.UtcNow;
        await InsertRowAsync("expired-row", userId, now.AddMinutes(-1));
        await InsertRowAsync("live-row", userId, now.AddHours(1));

        var deleted = await _harness.Factory.Services.GetRequiredService<HostSessionStore>().DeleteExpiredAsync(Ct);

        Assert.True(deleted >= 1, $"the sweep deleted {deleted} rows");
        var rows = await RowIdsAsync(email);
        Assert.DoesNotContain("expired-row", rows);
        Assert.Contains("live-row", rows);
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task Three_refreshes_in_a_row_keep_the_session_and_store_each_rotated_refresh_token()
    {
        var (email, login) = await SignedInAsync();
        var sessionId = SessionIdOf(LastCookie(login));
        var first = _harness.HostRefreshToken();
        var store = _harness.Factory.Services.GetRequiredService<HostSessionStore>();

        for (var round = 1; round <= 3; round++)
        {
            _harness.Clock.Advance(TimeSpan.FromMinutes(20));
            var response = await _harness.Client.GetAsync("/bff/user", Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"refresh {round} answered {(int) response.StatusCode}");

            var stored = await store.RetrieveAsync(sessionId, Ct);
            Assert.NotNull(stored);
            Assert.Equal(_harness.HostRefreshToken(), stored.Properties.GetTokenValue("refresh_token"));
        }

        Assert.NotEqual(first, _harness.HostRefreshToken());
        Assert.Single(await RowIdsAsync(email));
    }

    [Fact]
    public async Task A_tenant_switch_issues_a_new_session_id_and_the_old_cookie_stops_working()
    {
        var (email, login) = await SignedInAsync();
        var before = LastCookie(login);
        var second = await AddMembershipAsync(email, "Second Co");

        var switched = await _harness.SwitchAsync(second);

        Assert.Equal(HttpStatusCode.NoContent, switched.StatusCode);
        var after = LastCookie(switched);
        Assert.NotEqual(SessionIdOf(before), SessionIdOf(after));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(before));
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(after));
        Assert.Equal(second.Value, (await _harness.UserAsync()).GetProperty("tenantId").GetGuid());

        Assert.Equal([HostSessionCodec.Hash(SessionIdOf(after))], await RowIdsAsync(email));
        await using var owner = await OwnerAsync();
        Assert.Equal(
            [second.Value.ToString()],
            await TestDatabase.StringsAsync(owner, $"SELECT tenant_id::text FROM identity.bff_sessions WHERE id = '{HostSessionCodec.Hash(SessionIdOf(after))}'", Ct));
    }

    [Fact]
    public async Task Session_rows_never_reach_the_audit_trail()
    {
        var (email, _) = await SignedInAsync();
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
        await LogOutAsync();
        await InsertRowAsync("audit-expired-row", await UserIdAsync(email), _harness.Clock.UtcNow.AddMinutes(-1));
        await _harness.Factory.Services.GetRequiredService<HostSessionStore>().DeleteExpiredAsync(Ct);

        await using var owner = await OwnerAsync();
        Assert.Equal(0, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM identity.bff_sessions WHERE id = 'audit-expired-row'", Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM audit.entries WHERE entity_type = 'HostSessionTicket'", Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM audit.entries WHERE entity_type ILIKE '%HostSession%'", Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM audit.global_entries WHERE entity_type = 'HostSessionTicket'", Ct));
    }

    [Fact]
    public async Task A_damaged_ticket_is_no_session_a_401_never_a_500_its_row_is_kept_and_warned_once_a_minute()
    {
        var (email, login) = await SignedInAsync();
        var copy = LastCookie(login);
        var rowId = HostSessionCodec.Hash(SessionIdOf(copy));
        await WriteTicketAsync(rowId, [1, 2, 3, 4, 5, 6, 7, 8]);

        await AssertUnreadableIsKeptAndWarnedOnceAMinuteAsync(email, copy, rowId);
    }

    [Fact]
    public async Task A_ticket_protected_by_another_key_ring_is_no_session_a_401_never_a_500_its_row_is_kept_and_warned_once_a_minute()
    {
        var (email, login) = await SignedInAsync();
        var copy = LastCookie(login);
        var sessionId = SessionIdOf(copy);
        var ticket = await _harness.Factory.Services.GetRequiredService<HostSessionStore>().RetrieveAsync(sessionId, Ct);
        Assert.NotNull(ticket);
        var foreign = HostSessionCodec.Protect(HostSessionCodec.ProtectorFor(new EphemeralDataProtectionProvider(), sessionId), ticket);
        var rowId = HostSessionCodec.Hash(sessionId);
        await WriteTicketAsync(rowId, foreign);

        await AssertUnreadableIsKeptAndWarnedOnceAMinuteAsync(email, copy, rowId);
    }

    /// <summary>
    /// Security T78-10: an unreadable ticket is no session (401, never 500), the row stays (a key-ring fault must not end every
    /// session for good), and the warning is written at most once a minute on the store's clock.
    /// </summary>
    private async Task AssertUnreadableIsKeptAndWarnedOnceAMinuteAsync(string email, string cookie, string rowId)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(cookie));
        }

        Assert.Equal([rowId], await RowIdsAsync(email));
        Assert.Equal(1, UnreadableWarnings());

        _harness.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(cookie));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(cookie));

        Assert.Equal([rowId], await RowIdsAsync(email));
        Assert.Equal(2, UnreadableWarnings());
    }

    private int UnreadableWarnings() =>
        _logs.Lines.Count(line => line.EventId == 7801 && line.Level == LogLevel.Warning && line.Category == typeof(HostSessionStore).FullName);

    [Fact]
    public async Task A_ticket_copied_into_another_users_row_signs_nobody_in()
    {
        var (_, loginA) = await SignedInAsync();
        var cookieA = LastCookie(loginA);
        using var browserB = _harness.NewBrowser();
        var emailB = await NewConfirmedUserAsync();
        var cookieB = LastCookie(await BffHarness.LoginAsync(browserB, emailB));

        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE identity.bff_sessions SET ticket = (SELECT ticket FROM identity.bff_sessions WHERE id = '{HostSessionCodec.Hash(SessionIdOf(cookieA))}') WHERE id = '{HostSessionCodec.Hash(SessionIdOf(cookieB))}'",
                Ct);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusWithAsync(cookieB));
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(cookieA));
    }

    private async Task<(string Email, HttpResponseMessage Login)> SignedInAsync()
    {
        var email = await NewConfirmedUserAsync();
        return (email, await _harness.LoginAsync(email));
    }

    private async Task<string> NewConfirmedUserAsync()
    {
        var email = $"session-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        return email;
    }

    /// <summary>The status of <c>/bff/user</c> from a browser without a cookie jar that sends exactly this cookie.</summary>
    private async Task<HttpStatusCode> StatusWithAsync(string cookie)
    {
        using var client = _harness.Factory.CreateClient(new()
        {
            BaseAddress = new Uri(BffHarness.PublicOrigin),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/bff/user");
        request.Headers.Add("Cookie", $"{Cookie}={cookie}");
        using var response = await client.SendAsync(request, Ct);
        return response.StatusCode;
    }

    private static List<string> SessionCookieHeaders(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Where(value => value.StartsWith(Cookie, StringComparison.Ordinal)).ToList()
            : [];

    /// <summary>The value the browser keeps: a sign-out before a sign-in sends an empty deleting header first.</summary>
    private static string LastCookie(HttpResponseMessage response)
    {
        var header = SessionCookieHeaders(response).LastOrDefault(value => value.StartsWith(Cookie + "=", StringComparison.Ordinal)
            && !value.StartsWith(Cookie + "=;", StringComparison.Ordinal));
        Assert.True(header is not null, $"no {Cookie} cookie was set");
        return header[(Cookie.Length + 1)..header.IndexOf(';', StringComparison.Ordinal)];
    }

    /// <summary>The session id inside the cookie's protected ticket, read with the scheme's own format.</summary>
    private string SessionIdOf(string cookie)
    {
        var options = _harness.Factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthSchemes.Bff);
        var ticket = options.TicketDataFormat.Unprotect(cookie);
        Assert.NotNull(ticket);
        var claim = ticket.Principal.FindFirst(SessionIdClaim)?.Value;
        Assert.False(string.IsNullOrEmpty(claim), "the cookie's ticket names no session id");
        return claim;
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);

    /// <summary>The session rows of one user: the test class shares one database.</summary>
    private async Task<List<string>> RowIdsAsync(string email)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT id FROM identity.bff_sessions WHERE user_id = (SELECT id FROM identity.\"AspNetUsers\" WHERE email = '{email}') ORDER BY created_at",
            Ct);
    }

    private async Task<byte[]> TicketBytesAsync(string rowId)
    {
        await using var owner = await OwnerAsync();
        await using var command = new NpgsqlCommand("SELECT ticket FROM identity.bff_sessions WHERE id = @id", owner);
        command.Parameters.AddWithValue("id", rowId);
        return (byte[]) (await command.ExecuteScalarAsync(Ct) ?? throw new InvalidOperationException($"no row {rowId}"));
    }

    private async Task WriteTicketAsync(string rowId, byte[] ticket)
    {
        await using var owner = await OwnerAsync();
        await using var command = new NpgsqlCommand("UPDATE identity.bff_sessions SET ticket = @ticket WHERE id = @id", owner);
        command.Parameters.AddWithValue("ticket", ticket);
        command.Parameters.AddWithValue("id", rowId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private async Task InsertRowAsync(string rowId, Guid userId, DateTimeOffset expiresAt)
    {
        await using var owner = await OwnerAsync();
        await using var command = new NpgsqlCommand(
            "INSERT INTO identity.bff_sessions (id, user_id, tenant_id, ticket, created_at, signed_in_at, absolute_expires_at, expires_at) "
            + "VALUES (@id, @user, NULL, @ticket, @created, @created, @created + interval '24 hours', @expires)",
            owner);
        command.Parameters.AddWithValue("id", rowId);
        command.Parameters.AddWithValue("user", userId);
        command.Parameters.AddWithValue("ticket", new byte[] { 0 });
        command.Parameters.AddWithValue("created", expiresAt.AddHours(-8));
        command.Parameters.AddWithValue("expires", expiresAt);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private async Task<Guid> UserIdAsync(string email)
    {
        await using var owner = await OwnerAsync();
        return Guid.Parse(Assert.Single(await TestDatabase.StringsAsync(owner, $"SELECT id::text FROM identity.\"AspNetUsers\" WHERE email = '{email}'", Ct)));
    }

    private async Task<TenantId> AddMembershipAsync(string email, string company)
    {
        var tenant = TenantId.New();
        await using var owner = await OwnerAsync();
        await using var transaction = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, "SET LOCAL session_replication_role = replica", Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenants (id, name, country_code, base_currency, created_at) VALUES ('{tenant.Value}', '{company}', 'PL', 'PLN', now())",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
            INSERT INTO identity.tenant_memberships (id, user_id, tenant_id, status, created_at)
            SELECT gen_random_uuid(), id, '{tenant.Value}', 'Active', now() FROM identity."AspNetUsers" WHERE email = '{email}'
            """,
            Ct);
        await transaction.CommitAsync(Ct);
        return tenant;
    }

    private static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;
}
