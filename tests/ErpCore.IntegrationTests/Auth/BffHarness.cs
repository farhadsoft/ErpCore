using ErpCore.Infrastructure.Email;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.RateLimiting;
using ErpCore.IntegrationTests.Api;
using ErpCore.IntegrationTests.Identity;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.Modules.Reporting.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using Wolverine.Tracking;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The real host with its real OpenID Connect client, pointed at itself: the browser, the host and the token server all run in
/// process, so a login can be walked step by step and its cookies inspected. The SPA is not involved; it only ever talks to
/// <c>/bff</c> and <c>/api</c>.
/// </summary>
internal sealed partial class BffHarness : IAsyncLifetime
{
    public const string PublicOrigin = "https://localhost";

    public const string Password = "Str0ng!Passw0rd#";

    private readonly PostgresFixture _postgres;

    private readonly Action<IServiceCollection>? _configureServices;

    private readonly string _environment;
    private readonly bool _balanced;

    private readonly IdentityCertificates? _certificates;

    public BffHarness(
        PostgresFixture postgres,
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IServiceCollection>? configureServices = null,
        DateTimeOffset? now = null,
        string environment = "Development",
        bool balanced = false)
    {
        _balanced = balanced;
        _postgres = postgres;
        _configureServices = configureServices;
        _environment = environment;

        // Outside Development the host demands its own Identity certificates; they live as long as the harness.
        _certificates = environment == "Development" ? null : new IdentityCertificates();
        Clock = new FakeClock(now);
        BackchannelHandler = new RecordingHandler(() => Factory.Server.CreateHandler());
        Settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Identity__PublicOrigin"] = PublicOrigin,
            ["Identity__Bff__ClientSecret"] = "test-bff-secret",
            ["Identity__Bff__BackchannelBaseUrl"] = PublicOrigin,

            // Every request comes from the test server, so the per-address limit would otherwise count the whole test class as one client.
            ["RateLimiting__Strict__PermitLimit"] = "1000",
            ["RateLimiting__SignIn__PermitLimit"] = "1000",
            ["RateLimiting__StrictEmail__PermitLimit"] = "1000",
            ["RateLimiting__Refresh__PermitLimit"] = "1000",
            ["RateLimiting__Confirm__PermitLimit"] = "1000",
            ["RateLimiting__SignInFailures__PermitLimit"] = "1000",

            // With one client, the account's own limit is the one that locks; five keeps the lockout tests short.
            ["RateLimiting__AccountFailures__PermitLimit"] = "5",
        };
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            Settings[key] = value;
        }
    }

    public Dictionary<string, string?> Settings { get; }

    public FakeClock Clock { get; }

    public CapturingEmailTransport Emails { get; } = new();

    /// <summary>Every token response the host's backchannel received; the last one carries the session's refresh token.</summary>
    public IReadOnlyList<string> TokenResponses => BackchannelHandler.TokenResponses;

    private RecordingHandler BackchannelHandler { get; } = null!;

    public ApiFactory Factory { get; private set; } = null!;

    /// <summary>The owner connection of the test database: what a handler wrote, as opposed to what a query returns.</summary>
    public string OwnerConnectionString => _postgres.MigrationsConnectionString;

    public HttpClient Client { get; private set; } = null!;

    /// <summary>
    /// Runs the action inside a tracked Wolverine session: it returns once every message the action caused has been handled, so a
    /// test reads the state the handlers left instead of polling for it. <paramref name="assertOnTimeout"/> false returns the
    /// session at its bound instead of throwing, for a test whose own failure message names the state a timeout cannot. Neither
    /// form suits a host whose transport deliberately never acknowledges (<see cref="Inventory.StockMovedOutboxTests"/>, which
    /// waits with <see cref="Eventually"/>): there the session can never complete.
    /// </summary>
    public Task<ITrackedSession> TrackedAsync(Func<Task> action, bool assertOnTimeout = true)
    {
        var session = Factory.Host.Tracked();
        if (!assertOnTimeout)
        {
            session.DoNotAssertOnTimeout();
        }

        return session.ExecuteAndWaitAsync(_ => action());
    }

    /// <summary>
    /// Every test class of the collection shares one database, and with it one Wolverine envelope store. An outgoing envelope a
    /// finished host left behind is recovered by the next host, which sends it to an endpoint nobody serves any more; a tracked
    /// session then waits for a delivery that never comes and times out (the FirstBusinessFlowE2ETests flake). No test
    /// in the suite has a live outgoing envelope when a host starts, so any row here is litter: fail at its source, not later.
    /// </summary>
    private async Task NoEnvelopeLeftOutgoingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_postgres.MigrationsConnectionString, ct);
        if (await TestDatabase.CountAsync(owner, "SELECT count(to_regclass('wolverine.wolverine_outgoing_envelopes'))", ct) == 0)
        {
            return;   // the first host of the run has not created the store yet
        }

        var left = await TestDatabase.StringsAsync(
            owner,
            "SELECT destination || ' ' || message_type FROM wolverine.wolverine_outgoing_envelopes",
            ct);
        if (left.Count > 0)
        {
            throw new InvalidOperationException(
                $"An earlier host left {left.Count} outgoing envelope(s) in the shared Wolverine store: {string.Join(", ", left)}. "
                + "A test that parks envelopes must delete them when it disposes its host.");
        }
    }

    public async ValueTask InitializeAsync()
    {
        await NoEnvelopeLeftOutgoingAsync();

        Factory = new ApiFactory(
            _postgres,
            ApiFactory.EmptyPluginsDirectory(),
            _environment,
            _certificates,
            environmentVariables: Settings,
            balanced: _balanced,
            configureServices: services =>
            {
                services.AddSingleton<IClock>(Clock);
                services.AddSingleton<IEmailTransport>(Emails);
                services.Configure<OpenIdConnectOptions>(AuthSchemes.BffOidc, options =>
                {
                    options.BackchannelHttpHandler = BackchannelHandler;
                    options.TimeProvider = Clock;   // the same clock the app reads, so expiry and refresh agree
                });

                // They compare the stock with its balances and with the journal minutes after a start and would switch the stock reports
                // over in the middle of a class. A test that needs a comparison runs it itself.
                services.Remove(services.Single(service => service.ImplementationType == typeof(StockBalancesCheckService)));
                services.Remove(services.Single(service => service.ImplementationType == typeof(StockBooksCheckService)));
                _configureServices?.Invoke(services);
            });

        // Touch the server so the host starts and the Identity module has seeded the BFF client.
        _ = Factory.Services;
        Emails.BeforeRead = () => Factory.Services.GetRequiredService<IAccountMail>()
            .WhenSentAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();

        Client = Factory.CreateClient(new()
        {
            BaseAddress = new Uri(PublicOrigin),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        await SeedPkceClientAsync();
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        _certificates?.Dispose();
    }

    /// <summary>Creates a company through the account service: the same call the sign-up page makes.</summary>
    public async Task<TenantId> SignUpAsync(
        string email,
        string company = "Acme",
        string? password = null,
        string country = "PL",
        string currency = "PLN",
        string? taxId = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAccountService>().SignUpAsync(
            new SignUpRequest(company, country, currency, taxId, email, password ?? Password),
            new SignUpLinks(
                new Uri(PublicOrigin + "/Account/ConfirmEmail"),
                new Uri(PublicOrigin + "/Account/Login"),
                new Uri(PublicOrigin + "/Account/ForgotPassword")),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }

    /// <summary>The confirmation link of the last such message the host sent to an address.</summary>
    public Uri ConfirmationLinkFor(string email) =>
        Link(Emails.Messages.Last(m => m.To == email && m.Subject == "Confirm your ErpCore account").Text);

    /// <summary>Follows that link through the page a user would open: it asks for the password chosen at sign-up.</summary>
    public async Task ConfirmAsync(string email, string? password = null)
    {
        var response = await PostConfirmationLinkAsync(Client, ConfirmationLinkFor(email), password);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK && body.Contains("message success", StringComparison.Ordinal), $"the confirmation link answered {(int) response.StatusCode}: {body}");
    }

    /// <summary>Opens a confirmation link and posts its form with a password, in the browser given.</summary>
    public static async Task<HttpResponseMessage> PostConfirmationLinkAsync(HttpClient client, Uri link, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(link);

        var page = await client.GetAsync(link.PathAndQuery, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return await client.PostAsync(
            link.PathAndQuery,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["UserId"] = QueryValue(link, "userId"),
                ["Code"] = QueryValue(link, "code"),
                ["Password"] = password ?? Password,
                ["__RequestVerificationToken"] = HiddenValue(html, "__RequestVerificationToken"),
            }),
            TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Walks a whole login: the SPA's <c>/bff/login</c>, the authorize endpoint, the sign-in page, and back through
    /// <c>/signin-oidc</c>. Returns the last response, which is the redirect to the page the user asked for.
    /// </summary>
    public Task<HttpResponseMessage> LoginAsync(string email, string? password = null, string returnUrl = "/") =>
        LoginAsync(Client, email, password, returnUrl);

    /// <summary>A second browser: its own cookie jar, so two users can be signed in at once.</summary>
    public HttpClient NewBrowser() => Factory.CreateClient(new()
    {
        BaseAddress = new Uri(PublicOrigin),
        AllowAutoRedirect = false,
        HandleCookies = true,
    });

    public static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string? password = null, string returnUrl = "/")
    {
        ArgumentNullException.ThrowIfNull(client);

        var login = await client.GetAsync($"/bff/login?returnUrl={Uri.EscapeDataString(returnUrl)}");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var authorize = await client.GetAsync(PathOf(login));

        // The token server may still hold a session (a login after a company was revoked): it then answers with the form that posts
        // itself back and no password is asked again.
        if (authorize.StatusCode == HttpStatusCode.OK
            && await authorize.Content.ReadAsStringAsync(TestContext.Current.CancellationToken) is { } resumedHtml
            && AutoPostForm(resumedHtml) is { } resumedForm)
        {
            return await client.PostAsync(resumedForm.Action, new FormUrlEncodedContent(resumedForm.Fields));
        }

        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);

        var page = await client.GetAsync(PathOf(authorize));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        var posted = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(LoginForm(html, email, password ?? Password)));
        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);

        var formPage = await client.GetAsync(PathOf(posted));
        var form = await formPage.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return await client.PostAsync(AutoPostAction(form), new FormUrlEncodedContent(AutoPostFields(form)));
    }

    /// <summary>Posts to the sign-in page and returns the response, for tests about the page itself.</summary>
    public async Task<HttpResponseMessage> PostLoginAsync(string email, string? password = null, string returnUrl = "/")
    {
        var loginPage = await Client.GetAsync($"/Account/Login?returnUrl={Uri.EscapeDataString(returnUrl)}");
        var html = await loginPage.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return await Client.PostAsync("/Account/Login", new FormUrlEncodedContent(LoginForm(html, email, password ?? Password)));
    }

    /// <summary>Posts the resend-confirmation form, like a user who lost the first message.</summary>
    public async Task<HttpResponseMessage> PostResendAsync(string email)
    {
        var page = await Client.GetAsync("/Account/ResendConfirmation", TestContext.Current.CancellationToken);
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return await Client.PostAsync(
            "/Account/ResendConfirmation",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = email,
                ["__RequestVerificationToken"] = HiddenValue(html, "__RequestVerificationToken"),
            }),
            TestContext.Current.CancellationToken);
    }

    /// <summary>The antiforgery token, read from the cookie the host publishes for the SPA.</summary>
    public async Task<string> XsrfTokenAsync()
    {
        var response = await Client.GetAsync("/bff/user");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return CookieValue(response, "XSRF-TOKEN");
    }

    public async Task<JsonElement> UserAsync()
    {
        var response = await Client.GetAsync("/bff/user");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    /// <summary>Gets an authorization code for the public test client (PKCE), the way a native or test client would.</summary>
    public Task<string> AuthorizationCodeAsync(string scope = "openid email profile offline_access") =>
        AuthorizationCodeAsync(Client, scope);

    public async Task<string> AuthorizationCodeAsync(HttpClient client, string scope)
    {
        ArgumentNullException.ThrowIfNull(client);

        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var query = string.Join('&',
            $"client_id={TestCallbacks.PkceClientId}",
            $"redirect_uri={Uri.EscapeDataString(TestCallbacks.RedirectUri)}",
            "response_type=code",
            $"scope={Uri.EscapeDataString(scope)}",
            $"code_challenge={challenge}",
            "code_challenge_method=S256",
            "state=test");

        var response = await client.GetAsync($"/connect/authorize?{query}");
        if (response.StatusCode == HttpStatusCode.OK)
        {
            // form_post: the answer is a page that posts itself back to /signin-oidc.
            var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            response = await client.PostAsync(AutoPostAction(html), new FormUrlEncodedContent(AutoPostFields(html)));
        }

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var code = QueryValue(response.Headers.Location!, "code");
        Verifiers[code] = verifier;
        return code;
    }

    /// <summary>The verifier that belongs to a code issued by <see cref="AuthorizationCodeAsync"/>.</summary>
    public string VerifierOf(string code) => Verifiers[code];

    /// <summary>Redeems a code for tokens with the public test client, and returns the raw response.</summary>
    public Task<HttpResponseMessage> RedeemAsync(string code, string? verifier = null) =>
        PostTokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = TestCallbacks.PkceClientId,
            ["redirect_uri"] = TestCallbacks.RedirectUri,
            ["code"] = code,
            ["code_verifier"] = verifier ?? VerifierOf(code),
        });

    /// <summary>The refresh token of the last token response the host received: what its session carries.</summary>
    public string HostRefreshToken() =>
        BffHarness.Json(TokenResponses[^1]).GetProperty("refresh_token").GetString()
        ?? throw new InvalidOperationException("The token response carries no refresh token.");

    /// <summary>Refreshes with the host's own confidential client, the way the host does.</summary>
    public Task<HttpResponseMessage> RefreshAsBffAsync(string refreshToken) =>
        PostTokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = BffClient.ClientId,
            ["client_secret"] = "test-bff-secret",
            ["refresh_token"] = refreshToken,
        });

    public Task<HttpResponseMessage> RefreshAsync(string refreshToken, Guid? tenantId = null)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = TestCallbacks.PkceClientId,
            ["refresh_token"] = refreshToken,
        };
        if (tenantId is { } tenant)
        {
            form["tenant_id"] = tenant.ToString();
        }

        return PostTokenAsync(form);
    }

    /// <summary>A state change that carries the antiforgery token, like the SPA's <c>apiFetch</c> does.</summary>
    public Task<HttpResponseMessage> PostJsonAsync(string path, object body) => PostJsonAsync(Client, path, body);

    /// <summary>The same, from another browser: the acting member is the one the test means.</summary>
    public static async Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string path, object body) =>
        await PostJsonAsync(client, path, body, headers: null);

    /// <summary>The same, with headers of the test's own: an <c>Idempotency-Key</c> is the one that matters.</summary>
    public static async Task<HttpResponseMessage> PostJsonAsync(
        HttpClient client,
        string path,
        object body,
        IReadOnlyDictionary<string, string>? headers)
    {
        ArgumentNullException.ThrowIfNull(client);

        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-XSRF-TOKEN", await XsrfTokenAsync(client));
        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.Add(name, value);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>The antiforgery token of one browser.</summary>
    public static async Task<string> XsrfTokenAsync(HttpClient client)
    {
        var response = await client.GetAsync("/bff/user", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Single(value => value.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal))
            : throw new InvalidOperationException("no antiforgery cookie");
        return Uri.UnescapeDataString(cookie[(cookie.IndexOf('=') + 1)..cookie.IndexOf(';', cookie.IndexOf('='))]);
    }

    /// <summary>Moves one browser's session to another company.</summary>
    public static Task<HttpResponseMessage> SwitchAsync(HttpClient client, ErpCore.SharedKernel.TenantId tenantId) =>
        PostJsonAsync(client, "/bff/tenant", new { tenantId = tenantId.Value });

    /// <summary>Invites an address to the current company with the given roles (the administrator's session does it).</summary>
    public Task<HttpResponseMessage> InviteAsync(string email, IReadOnlyList<string> roles) =>
        InviteAsync(Client, email, roles);

    /// <summary>The same, from another browser: the acting administrator is the one the test means.</summary>
    public static Task<HttpResponseMessage> InviteAsync(HttpClient client, string email, IReadOnlyList<string> roles) =>
        PostJsonAsync(client, "/api/identity/members/invitations", new { email, roles });

    public Task<HttpResponseMessage> PutJsonAsync(string path, object body) => PutJsonAsync(Client, path, body);

    /// <summary>The same, from another browser: the acting member is the one the test means.</summary>
    public static async Task<HttpResponseMessage> PutJsonAsync(HttpClient client, string path, object body)
    {
        ArgumentNullException.ThrowIfNull(client);

        var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-XSRF-TOKEN", await XsrfTokenAsync(client));
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>The message a successful acceptance through the emailed link answers with.</summary>
    public const string InvitationAccepted = "Your password is saved and you have joined the company.";

    /// <summary>
    /// The link of the last invitation sent to an address that has no password yet: the page, the user, the membership and the code,
    /// as the message carries them.
    /// </summary>
    public InvitationLink InvitationLinkFor(string email) => InvitationLinksFor(email)[^1];

    /// <summary>Every invitation link sent to an address, oldest first: one per company that invited it, and one per resend.</summary>
    public IReadOnlyList<InvitationLink> InvitationLinksFor(string email) =>
    [
        .. Emails.Messages.Where(m => m.To == email).Select(message =>
        {
            var link = Link(message.Text);
            var query = System.Web.HttpUtility.ParseQueryString(link.Query);
            return new InvitationLink(link, Guid.Parse(query["userId"]!), Guid.Parse(query["membershipId"]!), query["code"]!);
        }),
    ];

    /// <summary>
    /// Opens an invitation link and posts its form with a password, in the browser given. The fields can be replaced, so a test can
    /// post a link that is not the one the page was opened with.
    /// </summary>
    public static async Task<HttpResponseMessage> PostInvitationLinkAsync(
        HttpClient client,
        InvitationLink link,
        string? password = null,
        Guid? membershipId = null,
        string? code = null,
        string? yourName = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(link);

        var page = await client.GetAsync(link.Uri.PathAndQuery, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return await client.PostAsync(
            "/Account/AcceptInvitation",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["UserId"] = link.UserId.ToString(),
                ["MembershipId"] = (membershipId ?? link.MembershipId).ToString(),
                ["Code"] = code ?? link.Code,
                ["NewPassword"] = password ?? Password,
                ["YourName"] = yourName ?? string.Empty,
                ["__RequestVerificationToken"] = HiddenValue(html, "__RequestVerificationToken"),
            }),
            TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Walks the invitation of a new user: the emailed link sets a password and accepts the invitation in one step, which also signs
    /// them in and confirms the address.
    /// </summary>
    public async Task AcceptInvitationAsync(string email)
    {
        // The invited person's own browser: a sign-in in the administrator's one ends the administrator's app session.
        using var theirs = NewBrowser();
        await AcceptInvitationAsync(theirs, email);
    }

    /// <summary>
    /// The same walk in a browser of the caller's: a shared host invites from its own company's session and accepts in the invited
    /// member's, so the administrator's session survives.
    /// </summary>
    public async Task AcceptInvitationAsync(HttpClient client, string email)
    {
        var accepted = await PostInvitationLinkAsync(client, InvitationLinkFor(email));
        var body = await accepted.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(accepted.StatusCode == HttpStatusCode.OK && body.Contains(InvitationAccepted, StringComparison.Ordinal), $"the invitation link answered {(int) accepted.StatusCode}: {body}");
    }

    public Task<HttpResponseMessage> SwitchAsync(ErpCore.SharedKernel.TenantId tenantId) =>
        PostJsonAsync("/bff/tenant", new { tenantId = tenantId.Value });

    public Task<HttpResponseMessage> PostTokenAsync(IDictionary<string, string> form) =>
        Client.PostAsync("/connect/token", new FormUrlEncodedContent(form));

    public static JsonElement Json(string body) => JsonDocument.Parse(body).RootElement.Clone();

    public static string QueryValue(Uri uri, string name) =>
        System.Web.HttpUtility.ParseQueryString(uri.Query)[name]
        ?? throw new InvalidOperationException($"{name} is missing from {uri}.");

    private Dictionary<string, string> Verifiers { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Submits the page the authorize endpoint answers with when the client asked for <c>response_mode=form_post</c>: OpenIddict
    /// renders a form that posts itself to <c>/signin-oidc</c>, exactly as a browser would.
    /// </summary>
    public async Task<HttpResponseMessage> SubmitAsync(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);

        using (response)
        {
            var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            var form = AutoPostForm(html) ?? throw new InvalidOperationException($"The response is not a form_post page: {(int) response.StatusCode} {html[..Math.Min(200, html.Length)]}");
            return await Client.PostAsync(form.Action, new FormUrlEncodedContent(form.Fields));
        }
    }

    /// <summary>The action of the self-submitting form an authorize response carries (<c>response_mode=form_post</c>).</summary>
    public static string AutoPostAction(string html) =>
        (AutoPostForm(html) ?? throw new InvalidOperationException("The page is not a form_post page.")).Action;

    /// <summary>The fields of that form, already HTML-decoded.</summary>
    public static Dictionary<string, string> AutoPostFields(string html) =>
        (AutoPostForm(html) ?? throw new InvalidOperationException("The page is not a form_post page.")).Fields;

    /// <summary>The self-submitting form an authorize response may carry (<c>response_mode=form_post</c>).</summary>
    private static (string Action, Dictionary<string, string> Fields)? AutoPostForm(string html)
    {
        var form = Regex.Match(html, "<form[^>]*action=\"([^\"]+)\"[^>]*>");
        if (!form.Success)
        {
            return null;
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match input in Regex.Matches(html, "<input[^>]*>"))
        {
            var name = Regex.Match(input.Value, "name=\"([^\"]+)\"");
            var value = Regex.Match(input.Value, "value=\"([^\"]*)\"");
            if (name.Success)
            {
                fields[WebUtility.HtmlDecode(name.Groups[1].Value)] = WebUtility.HtmlDecode(value.Success ? value.Groups[1].Value : string.Empty);
            }
        }

        return (WebUtility.HtmlDecode(form.Groups[1].Value), fields);
    }

    /// <summary>Requests the redirect target of <paramref name="response"/> with the harness client.</summary>
    public Task<HttpResponseMessage> GetNextAsync(HttpResponseMessage response) => Client.GetAsync(PathOf(response));

    /// <summary>The next hop of a redirect, as a path this client can request. An absolute URI to another host is left alone.</summary>
    public static string PathOf(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var location = response.Headers.Location ?? throw new InvalidOperationException($"Expected a redirect, got {(int) response.StatusCode}.");
        return location.IsAbsoluteUri && !location.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            ? location.OriginalString
            : location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    private async Task SeedPkceClientAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        if (await manager.FindByClientIdAsync(TestCallbacks.PkceClientId, TestContext.Current.CancellationToken) is not null)
        {
            return;
        }

        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = TestCallbacks.PkceClientId,
            ClientType = ClientTypes.Public,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = "Integration test client",
            RedirectUris = { new Uri(TestCallbacks.RedirectUri) },
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + Scopes.Email,
                Permissions.Prefixes.Scope + Scopes.Profile,
                Permissions.Prefixes.Scope + Scopes.OfflineAccess,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        }, TestContext.Current.CancellationToken);
    }

    /// <summary>The token of a <c>Set-Cookie</c> header on a response.</summary>
    public static string CookieValue(HttpResponseMessage response, string name)
    {
        var header = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(value => value.StartsWith(name + "=", StringComparison.Ordinal))
            : null;
        return header is null
            ? throw new InvalidOperationException($"{name} is not among the response cookies: {string.Join(" | ", response.Headers.TryGetValues("Set-Cookie", out var all) ? all : [])}")
            : Uri.UnescapeDataString(header[(name.Length + 1)..header.IndexOf(';', name.Length + 1)]);
    }

    /// <summary>The one link in a message body. The plain-text part puts it after a label, so it ends at the first whitespace.</summary>
    public static Uri Link(string text) => new(LinkPattern().Match(text).Value);

    [GeneratedRegex("https://[^\\s\"]+")]
    private static partial Regex LinkPattern();

    /// <summary>The sign-in form of a rendered page: the two fields a user types, the return path and the antiforgery token.</summary>
    public static Dictionary<string, string> LoginForm(string html, string email, string password) => new()
    {
        ["Email"] = email,
        ["Password"] = password,
        ["ReturnUrl"] = WebUtility.HtmlDecode(HiddenValue(html, "ReturnUrl")),
        ["__RequestVerificationToken"] = HiddenValue(html, "__RequestVerificationToken"),
    };

    public static string HiddenValue(string html, string name)
    {
        var match = Regex.Match(html, "name=\"" + Regex.Escape(name) + "\"[^>]*value=\"([^\"]*)\"");
        Assert.True(match.Success, $"The page has no hidden field {name}.");
        return match.Groups[1].Value;
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>An emailed invitation link of a user without a password.</summary>
internal sealed record InvitationLink(Uri Uri, Guid UserId, Guid MembershipId, string Code);
