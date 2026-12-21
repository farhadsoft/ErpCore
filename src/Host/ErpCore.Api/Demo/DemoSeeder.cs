using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpCore.Api.Bff;
using ErpCore.Infrastructure.Hosting;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.SharedKernel;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.WebUtilities;

namespace ErpCore.Api.Demo;

/// <summary>
/// Builds the demo company after the host has started, through the running HTTP API: the same endpoints, permissions and guards a
/// browser goes through, so a seed that succeeds proves the stack works. It runs once, reports what it did, and never stops the host.
/// <para>
/// The company is signed up through <see cref="IAccountService"/> because the sign-up page needs a browser, and the session is
/// obtained by walking the real login redirects. Everything after that is a JSON call with the antiforgery header, like the SPA.
/// </para>
/// </summary>
internal sealed partial class DemoSeeder(
    IServiceProvider services,
    DemoMailbox mailbox,
    IConfiguration configuration,
    IClock clock,
    IHostApplicationLifetime lifetime,
    ILogger<DemoSeeder> logger) : BackgroundService
{
    private const string CreditNoteKind = "credit_note";

    // The company the seed builds: Polish unless Demo:Locale names another (az, uk, de). Read once, so a bad value fails the seed's first step.
    private readonly DemoProfile profile = DemoProfile.Resolve(configuration);

    // The wire says yyyy-MM-dd everywhere, and every amount is a decimal string (see SalesWire).
    private const string DateFormat = "yyyy-MM-dd";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await WaitForStartAsync(stoppingToken);

            using var client = NewClient();
            await SeedAsync(client, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping; there is nobody left to read the result.
        }
        catch (Exception exception)
        {
            // A seed that fails must not take the host with it: the stack stays usable and local-up.sh reports the failure.
            LogFailed(logger, exception);
        }
    }

    private async Task WaitForStartAsync(CancellationToken cancellationToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await started.Task.WaitAsync(cancellationToken);
    }

    private async Task SeedAsync(HttpClient client, CancellationToken cancellationToken)
    {
        if (await SignUpAsync(cancellationToken) is not { } company)
        {
            // The admin already exists, so a previous run got this far. The posted credit note is written last: it is the only proof
            // that the run also finished, and it tells a half-seeded company from a complete one.
            await LoginAsync(client, DemoSeed.AdminEmail, cancellationToken);
            var notes = await GetAsync(client, $"/api/sales/invoices?kind={CreditNoteKind}&status=posted", cancellationToken);
            if (notes.ValueKind == JsonValueKind.Array && notes.GetArrayLength() > 0)
            {
                LogAlreadyPresent(logger);
                return;
            }

            LogIncomplete(logger);
            return;
        }

        await ConfirmAdminAsync(cancellationToken);
        await LoginAsync(client, DemoSeed.AdminEmail, cancellationToken);

        await InviteSalesAsync(client, cancellationToken);
        var master = await CreateMasterDataAsync(client, cancellationToken);
        var invoices = await CreateInvoicesAsync(client, master, cancellationToken);
        await CreatePaymentsAsync(client, invoices, cancellationToken);
        invoices = invoices with { CreditNote = await CreateCreditNoteAsync(client, invoices, cancellationToken) };
        await WaitForLedgerAsync(client, cancellationToken);
        await CheckNumbersAsync(client, master, invoices, cancellationToken);

        LogSeeded(logger, DemoSeed.AdminEmail, DemoSeed.SalesEmail);
    }

    /// <summary>Creates the company and its admin and returns its id, or null when the address is already taken.</summary>
    private async Task<TenantId?> SignUpAsync(CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<IAccountService>();
        var origin = PublicOrigin.Get(configuration);
        var request = new SignUpRequest(profile.CompanyName, profile.Country, profile.Currency, profile.CompanyTaxId, DemoSeed.AdminEmail, DemoSeed.Password);
        var links = new SignUpLinks(
            new Uri(origin, "/Account/ConfirmEmail"),
            new Uri(origin, "/Account/Login"),
            new Uri(origin, "/Account/ForgotPassword"));

        var result = await accounts.SignUpAsync(request, links, cancellationToken);
        if (result.IsSuccess)
        {
            return result.Value;
        }

        return result.Error!.Code == "identity.email_taken"
            ? null
            : throw new InvalidOperationException($"Demo seed: sign-up failed with {result.Error.Code}: {result.Error.Message}");
    }

    private async Task ConfirmAdminAsync(CancellationToken cancellationToken)
    {
        var link = mailbox.LastLink(DemoSeed.AdminEmail);
        var query = QueryHelpers.ParseQuery(link.Query);
        await using var scope = services.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<IAccountService>();

        var result = await accounts.ConfirmEmailAsync(
            Guid.Parse(query["userId"].ToString(), CultureInfo.InvariantCulture),
            query["code"].ToString(),
            cancellationToken);

        if (result.IsFailure)
        {
            throw new InvalidOperationException($"Demo seed: confirming the admin failed with {result.Error!.Code}.");
        }
    }

    /// <summary>
    /// Invites the sales user through the API, then takes the invitation link the mail carries: its page sets the first password,
    /// confirms the address and accepts the membership in one step. It runs in a browser of its own, so the sales user's sign-in never
    /// replaces the administrator's session.
    /// </summary>
    private async Task InviteSalesAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        await PostAsync(
            admin,
            "/api/identity/members/invitations",
            new { email = DemoSeed.SalesEmail, roles = new[] { SalesRole } },
            cancellationToken);

        using var sales = NewClient();
        var linkPage = await GetPageAsync(sales, mailbox.LastLink(DemoSeed.SalesEmail).PathAndQuery, cancellationToken);
        var accepted = await PostFormAsync(
            sales,
            "/Account/AcceptInvitation",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["UserId"] = HiddenValue(linkPage, "UserId"),
                ["MembershipId"] = HiddenValue(linkPage, "MembershipId"),
                ["Code"] = WebUtility.HtmlDecode(HiddenValue(linkPage, "Code")),
                ["NewPassword"] = DemoSeed.Password,
                ["__RequestVerificationToken"] = HiddenValue(linkPage, "__RequestVerificationToken"),
            },
            cancellationToken);

        // Every outcome renders the page with a message; only this one means the password is set and the invitation accepted.
        if (accepted is not { Status: HttpStatusCode.OK } || !accepted.Body.Contains("you have joined the company", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"Demo seed: the invitation link did not accept ({(int)accepted.Status} {accepted.Location}): {Head(accepted.Body)}"));
        }
    }

    private const string SalesRole = "Sales";

    private async Task<DemoMasterData> CreateMasterDataAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var warehouse = (await PostAsync(
            client,
            "/api/inventory/warehouses",
            new { code = "MAIN", name = profile.Warehouse, isActive = true },
            cancellationToken)).GetProperty("id").GetGuid();

        var acme = await CreateCustomerAsync(client, profile.FirstCustomer, cancellationToken);

        var nordic = await CreateCustomerAsync(client, profile.SecondCustomer, cancellationToken);

        var widget = await CreateProductAsync(client, "WIDGET", profile.WidgetName, cancellationToken);
        var gadget = await CreateProductAsync(client, "GADGET", profile.GadgetName, cancellationToken);
        var sample = await CreateProductAsync(client, "SAMPLE", profile.SampleName, cancellationToken);

        await ReceiveAsync(client, warehouse, widget, 100m, 10m, cancellationToken);
        await ReceiveAsync(client, warehouse, gadget, 50m, 25m, cancellationToken);
        await ReceiveAsync(client, warehouse, sample, 20m, 0m, cancellationToken);

        return new DemoMasterData(warehouse, acme, nordic, widget, gadget, sample);
    }

    private async Task<Guid> CreateCustomerAsync(HttpClient client, DemoCustomer demoCustomer, CancellationToken cancellationToken)
    {
        var customer = await PostAsync(
            client,
            "/api/metadata/records/customer",
            new { data = new Dictionary<string, object> { ["name"] = demoCustomer.Name, ["kind"] = "legal", ["country"] = profile.Country, ["taxId"] = demoCustomer.TaxId } },
            cancellationToken);

        return customer.GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateProductAsync(HttpClient client, string code, string name, CancellationToken cancellationToken)
    {
        var product = await PostAsync(
            client,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object>
                {
                    ["code"] = code,
                    ["name"] = name,
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = profile.VatRate,
                    ["isActive"] = true,
                },
            },
            cancellationToken);

        return product.GetProperty("id").GetGuid();
    }

    private static Task<JsonElement> ReceiveAsync(HttpClient client, Guid warehouse, Guid product, decimal quantity, decimal unitCost, CancellationToken cancellationToken) =>
        PostAsync(
            client,
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = DecimalText.Format(quantity), unitCost = DecimalText.Format(unitCost) } } },
            cancellationToken);

    private async Task<DemoInvoices> CreateInvoicesAsync(
        HttpClient client,
        DemoMasterData master,
        CancellationToken cancellationToken)
    {
        // Issued twenty days ago and due in fourteen, so the first invoice is six days overdue and lands in the 1-30 bucket.
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        var issue = today.AddDays(-20);
        var due = issue.AddDays(14);

        var overdue = await PostAsync(
            client,
            "/api/sales/invoices",
            new
            {
                customerId = master.Acme,
                issueDate = Date(issue),
                dueDate = Date(due),
                warehouseId = master.Warehouse,
                lines = new[]
                {
                    new { productId = master.Widget, quantity = "5", unitPrice = "20.00", discountPercent = "0" },
                    new { productId = master.Sample, quantity = "2", unitPrice = "5.00", discountPercent = "0" },
                },
            },
            cancellationToken);

        var overdueId = overdue.GetProperty("id").GetGuid();
        await PostAndNumberAsync(client, $"/api/sales/invoices/{overdueId}/post", new { }, cancellationToken);

        // No due date on this one: the ageing report ages it from the issue date, which is the behaviour worth seeing by hand.
        var plain = await PostAsync(
            client,
            "/api/sales/invoices",
            new
            {
                customerId = master.Nordic,
                issueDate = Date(issue),
                warehouseId = master.Warehouse,
                lines = new[] { new { productId = master.Gadget, quantity = "2", unitPrice = "40.00", discountPercent = "0" } },
            },
            cancellationToken);

        var plainId = plain.GetProperty("id").GetGuid();
        var posted = await PostAndNumberAsync(client, $"/api/sales/invoices/{plainId}/post", new { }, cancellationToken);
        var line = posted.GetProperty("lines")[0].GetProperty("id").GetGuid();

        return new DemoInvoices(overdueId, plainId, line, today);
    }

    private async Task CreatePaymentsAsync(HttpClient client, DemoInvoices invoices, CancellationToken cancellationToken)
    {
        await PostAsync(
            client,
            "/api/payments/payments",
            new
            {
                invoiceId = invoices.Overdue,
                amount = "50.00",
                method = "bank",
                paymentDate = Date(invoices.Today),
            },
            cancellationToken);

        LogUnallocatedSkipped(logger);
    }

    private static async Task<Guid> CreateCreditNoteAsync(HttpClient client, DemoInvoices invoices, CancellationToken cancellationToken)
    {
        var note = await PostAsync(
            client,
            $"/api/sales/invoices/{invoices.Plain}/credit-notes",
            new { issueDate = Date(invoices.Today), lines = new[] { new { invoiceLineId = invoices.PlainLine, quantity = "1" } } },
            cancellationToken);

        var noteId = note.GetProperty("id").GetGuid();
        await PostAndNumberAsync(client, $"/api/sales/invoices/{noteId}/post", new { }, cancellationToken);
        return noteId;
    }

    /// <summary>The ledger posts from an event the invoice publishes, so the trial balance settles a moment after the response.</summary>
    private static async Task WaitForLedgerAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var last = string.Empty;
        for (var attempt = 0; attempt < 60; attempt++)
        {
            var balance = await GetAsync(client, "/api/ledger/trial-balance", cancellationToken);
            last = balance.GetRawText();
            if (balance.GetProperty("unresolvedPostingFailures").GetInt32() == 0
                && Amount(balance.GetProperty("totalDebit")) == Amount(balance.GetProperty("totalCredit"))
                && balance.GetProperty("rows").GetArrayLength() > 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }

        throw new InvalidOperationException($"Demo seed: the ledger did not balance within 60s: {last}");
    }

    /// <summary>
    /// The numbers a reviewer expects on the reports page. A mismatch is a failure and not an expectation to adjust: either the seed
    /// wrote something else or a module changed how it calculates, and both are worth stopping for.
    /// </summary>
    private async Task CheckNumbersAsync(
        HttpClient client,
        DemoMasterData master,
        DemoInvoices invoices,
        CancellationToken cancellationToken)
    {
        // The invoices are fixed (A: 5 x 20.00 and 2 x 5.00, B: 2 x 40.00, 50.00 paid on A, one B unit credited), so the expected
        // amounts follow from the profile's VAT rate alone: at 23% they are the numbers the reports page has always shown.
        var vatA = Vat(100.00m) + Vat(10.00m);
        var grossA = 110.00m + vatA;
        var grossB = 80.00m + Vat(80.00m);
        var grossNote = 40.00m + Vat(40.00m);

        var overdue = await GetAsync(client, $"/api/payments/receivables/{invoices.Overdue}", cancellationToken);
        Check("invoice A outstanding", grossA - 50.00m, Amount(overdue.GetProperty("outstanding")));

        var plain = await GetAsync(client, $"/api/payments/receivables/{invoices.Plain}", cancellationToken);
        Check("invoice B credited", grossNote, Amount(plain.GetProperty("credited")));
        Check("invoice B outstanding", grossB - grossNote, Amount(plain.GetProperty("outstanding")));

        var a = await GetAsync(client, $"/api/sales/invoices/{invoices.Overdue}", cancellationToken);
        Check("invoice A net", 110.00m, Amount(a.GetProperty("net")));
        Check("invoice A VAT", vatA, Amount(a.GetProperty("vat")));
        Check("invoice A gross", grossA, Amount(a.GetProperty("gross")));

        var b = await GetAsync(client, $"/api/sales/invoices/{invoices.Plain}", cancellationToken);
        Check("invoice B gross", grossB, Amount(b.GetProperty("gross")));

        // A credit note states its own amounts as positive, like every document; the kind is what subtracts it, and the receivable's
        // credited total above is where the subtraction shows. So this pins the note's total, not a minus sign.
        var note = await GetAsync(client, $"/api/sales/invoices/{invoices.CreditNote}", cancellationToken);
        Check("credit note gross", grossNote, Amount(note.GetProperty("gross")));

        Check("WIDGET stock", 95m, await BalanceAsync(client, master.Warehouse, master.Widget, cancellationToken));
        Check("GADGET stock", 49m, await BalanceAsync(client, master.Warehouse, master.Gadget, cancellationToken));
        Check("SAMPLE stock", 18m, await BalanceAsync(client, master.Warehouse, master.Sample, cancellationToken));
    }

    /// <summary>The profile's VAT on one line's net amount, rounded to the cent the way a posted line is.</summary>
    private decimal Vat(decimal net) =>
        Math.Round(net * decimal.Parse(profile.VatRate, CultureInfo.InvariantCulture) / 100m, 2, MidpointRounding.AwayFromZero);

    private static async Task<decimal> BalanceAsync(HttpClient client, Guid warehouse, Guid product, CancellationToken cancellationToken)
    {
        var balance = await GetAsync(client, $"/api/inventory/balances?warehouseId={warehouse}&productId={product}", cancellationToken);
        return Amount(balance.GetProperty("quantity"));
    }

    private static void Check(string what, decimal expected, decimal actual)
    {
        if (expected != actual)
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"Demo seed check: {what} expected {expected}, got {actual}"));
        }
    }

    /// <summary>Walks the login the way a browser does: <c>/bff/login</c>, the authorize endpoint, the form, and back.</summary>
    private static async Task LoginAsync(HttpClient client, string email, CancellationToken cancellationToken)
    {
        using var login = await client.GetAsync($"/bff/login?returnUrl={Uri.EscapeDataString("/")}", cancellationToken);
        Expect(login.StatusCode, HttpStatusCode.Redirect, "/bff/login", string.Empty);

        using var authorize = await client.GetAsync(PathOf(login), cancellationToken);
        var authorizeBody = await authorize.Content.ReadAsStringAsync(cancellationToken);

        // A token server that still holds a session answers with the form that posts itself back, and asks for no password.
        if (authorize.StatusCode == HttpStatusCode.OK && AutoPostForm(authorizeBody) is { } resumed)
        {
            using var resumedForm = await client.PostAsync(resumed.Action, new FormUrlEncodedContent(resumed.Fields), cancellationToken);
            Expect(resumedForm.StatusCode, HttpStatusCode.Redirect, "the sign-in resume form", string.Empty);
            return;
        }

        Expect(authorize.StatusCode, HttpStatusCode.Redirect, "/connect/authorize", authorizeBody);

        using var page = await client.GetAsync(PathOf(authorize), cancellationToken);
        var html = await page.Content.ReadAsStringAsync(cancellationToken);
        Expect(page.StatusCode, HttpStatusCode.OK, "/Account/Login", html);

        var form = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Email"] = email,
            ["Password"] = DemoSeed.Password,
            ["ReturnUrl"] = WebUtility.HtmlDecode(HiddenValue(html, "ReturnUrl")),
            ["__RequestVerificationToken"] = HiddenValue(html, "__RequestVerificationToken"),
        };

        using var posted = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(form), cancellationToken);
        Expect(posted.StatusCode, HttpStatusCode.Redirect, "/Account/Login", await posted.Content.ReadAsStringAsync(cancellationToken));

        using var formPage = await client.GetAsync(PathOf(posted), cancellationToken);
        var formHtml = await formPage.Content.ReadAsStringAsync(cancellationToken);
        var autoPost = AutoPostForm(formHtml)
            ?? throw new InvalidOperationException($"Demo seed: the authorize response is not a form_post page: {Head(formHtml)}");

        using var signedIn = await client.PostAsync(autoPost.Action, new FormUrlEncodedContent(autoPost.Fields), cancellationToken);
        Expect(signedIn.StatusCode, HttpStatusCode.Redirect, "/bff/signin-oidc", await signedIn.Content.ReadAsStringAsync(cancellationToken));
    }

    /// <summary>A browser of its own: its own cookie jar, and every redirect asserted by hand.</summary>
    private HttpClient NewClient() => new(new DemoCookieJar
    {
        InnerHandler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false },
    })
    {
        BaseAddress = BffAuthentication.BackchannelBase(configuration),
        Timeout = TimeSpan.FromSeconds(60),
    };

    private static async Task<string> GetPageAsync(HttpClient client, string path, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(path, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Expect(response.StatusCode, HttpStatusCode.OK, path, body);
        return body;
    }

    /// <summary>
    /// Posts one of the token server's own forms: a page, not <c>/api</c>, so there is no antiforgery header to send. The status and
    /// the redirect are returned rather than asserted, because a page answers with either on success.
    /// </summary>
    private static async Task<FormAnswer> PostFormAsync(
        HttpClient client,
        string path,
        Dictionary<string, string> fields,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsync(path, new FormUrlEncodedContent(fields), cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var location = response.Headers.Location;
        return new FormAnswer(
            response.StatusCode,
            location is null ? string.Empty : location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString,
            body);
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, string path, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(path, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Expect(response.StatusCode, HttpStatusCode.OK, path, body);
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    /// <summary>Creates a document: 201 and the new document.</summary>
    private static Task<JsonElement> PostAsync(HttpClient client, string path, object body, CancellationToken cancellationToken) =>
        PostAsync(client, path, body, HttpStatusCode.Created, cancellationToken);

    /// <summary>Posts a document: 200 and the numbered document.</summary>
    private static Task<JsonElement> PostAndNumberAsync(HttpClient client, string path, object body, CancellationToken cancellationToken) =>
        PostAsync(client, path, body, HttpStatusCode.OK, cancellationToken);

    /// <summary>A JSON POST that carries the antiforgery header, exactly like the SPA's <c>apiFetch</c>.</summary>
    private static async Task<JsonElement> PostAsync(
        HttpClient client,
        string path,
        object body,
        HttpStatusCode expected,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("X-XSRF-TOKEN", await XsrfTokenAsync(client, cancellationToken));

        using var response = await client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        Expect(response.StatusCode, expected, path, text);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    private static async Task<string> XsrfTokenAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync("/bff/user", cancellationToken);
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            throw new InvalidOperationException("Demo seed: /bff/user set no antiforgery cookie.");
        }

        var cookie = cookies.FirstOrDefault(value => value.StartsWith(BffAuthentication.AntiforgeryCookie + "=", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("Demo seed: /bff/user set no antiforgery cookie.");
        return Uri.UnescapeDataString(cookie[(BffAuthentication.AntiforgeryCookie.Length + 1)..cookie.IndexOf(';', BffAuthentication.AntiforgeryCookie.Length + 1)]);
    }

    private static void Expect(HttpStatusCode actual, HttpStatusCode expected, string what, string body)
    {
        if (actual != expected)
        {
            throw new InvalidOperationException($"Demo seed: {what} answered {(int)actual}, expected {(int)expected}: {Head(body)}");
        }
    }

    private static string Head(string body) => body.Length <= 500 ? body : body[..500];

    private static string PathOf(HttpResponseMessage response)
    {
        var location = response.Headers.Location ?? throw new InvalidOperationException($"Demo seed: expected a redirect, got {(int)response.StatusCode}.");
        return location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    /// <summary>The form the authorize endpoint answers with when the client asked for <c>response_mode=form_post</c>.</summary>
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

    private static string HiddenValue(string html, string name)
    {
        var match = Regex.Match(html, "name=\"" + Regex.Escape(name) + "\"[^>]*value=\"([^\"]*)\"");
        return match.Success
            ? match.Groups[1].Value
            : throw new InvalidOperationException($"Demo seed: the sign-in page has no hidden field {name}.");
    }

    private static string Date(DateOnly value) => value.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static decimal Amount(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException($"Demo seed: expected a decimal string, got {element.ValueKind}.");
        }

        return decimal.Parse(element.GetString()!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo data already present")]
    private static partial void LogAlreadyPresent(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Demo seed incomplete — an admin exists but the credit note does not. Run scripts/local-up.sh --reset --seed")]
    private static partial void LogIncomplete(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo seed: unallocated payment skipped, the API has no unallocated payments")]
    private static partial void LogUnallocatedSkipped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo data seeded: {AdminEmail} / {SalesEmail}")]
    private static partial void LogSeeded(ILogger logger, string adminEmail, string salesEmail);

    [LoggerMessage(Level = LogLevel.Error, Message = "Demo seed failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);

    /// <summary>What a posted page answered: its status, where it redirects, and its body.</summary>
    private sealed record FormAnswer(HttpStatusCode Status, string Location, string Body);

    private sealed record DemoMasterData(Guid Warehouse, Guid Acme, Guid Nordic, Guid Widget, Guid Gadget, Guid Sample);

    private sealed record DemoInvoices(Guid Overdue, Guid Plain, Guid PlainLine, DateOnly Today)
    {
        public Guid CreditNote { get; init; }
    }
}
