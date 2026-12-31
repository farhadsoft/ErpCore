using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpCore.Api.Bff;
using ErpCore.Infrastructure.Hosting;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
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

    // The company the seed builds: German unless Demo:Locale names another (az, uk, pl). Read once, so a bad value fails the seed's first step.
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
        await CreateOrdersAsync(client, master, cancellationToken);
        var invoices = await CreateInvoicesAsync(client, master, cancellationToken);
        await CreatePaymentsAsync(client, invoices, cancellationToken);
        var creditNote = await CreateCreditNoteAsync(client, master, invoices, cancellationToken);
        await WaitForLedgerAsync(client, cancellationToken);
        await CheckNumbersAsync(client, master, invoices, creditNote, cancellationToken);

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
            // The confirmation mail leaves behind the answer, and the next step reads its link.
            await services.GetRequiredService<IAccountMail>().WhenSentAsync(cancellationToken);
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
            DemoSeed.Password,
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
        var extras = profile.Extras;
        await SetCompanyDetailsAsync(client, cancellationToken);

        var warehouse = (await PostAsync(
            client,
            "/api/inventory/warehouses",
            new { code = "MAIN", name = profile.Warehouse, isActive = true },
            cancellationToken)).GetProperty("id").GetGuid();

        var showroom = (await PostAsync(
            client,
            "/api/inventory/warehouses",
            new { code = "SHOW", name = extras.SecondWarehouse, isActive = true },
            cancellationToken)).GetProperty("id").GetGuid();

        var customers = new List<Guid>();
        foreach (var (index, customer) in new[] { profile.FirstCustomer, profile.SecondCustomer }.Concat(extras.MoreCustomers).Index())
        {
            customers.Add(await CreateCustomerAsync(client, customer, index, cancellationToken));
        }

        foreach (var (index, name) in extras.Suppliers.Index())
        {
            await CreatePartyAsync(client, "supplier", name, null, index + customers.Count, cancellationToken);
        }

        // Goods leave on their invoice's date (decision 190), so they arrive before the oldest demo invoice.
        var arrived = Today().AddDays(-90);
        string[] names = [profile.WidgetName, profile.GadgetName, profile.SampleName, .. extras.MoreGoods, extras.ServiceName];
        var products = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var (index, product) in DemoPlan.Products.Index())
        {
            var id = await CreateProductAsync(client, product, names[index], cancellationToken);
            products[product.Code] = id;
            if (product.IsGoods)
            {
                await ReceiveAsync(client, warehouse, id, product.Stock, product.Cost, arrived, cancellationToken);
            }
        }

        await SetPricesAsync(client, products, cancellationToken);

        // Stock in the second warehouse comes from a transfer, like a shop floor restocked from the back room.
        await PostAsync(
            client,
            "/api/inventory/transfers",
            new
            {
                warehouseId = warehouse,
                targetWarehouseId = showroom,
                lines = DemoPlan.Transfer
                    .Select(line => new { productId = products[line.Product], quantity = line.Quantity.ToString(CultureInfo.InvariantCulture) })
                    .ToArray(),
            },
            cancellationToken);

        return new DemoMasterData(warehouse, showroom, customers, products);
    }

    /// <summary>The company's invented address and contact line, so the company page and the printed documents are not blank.</summary>
    private async Task SetCompanyDetailsAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var extras = profile.Extras;
        await SendAsync(
            client,
            HttpMethod.Put,
            "/api/identity/company",
            new
            {
                name = profile.CompanyName,
                taxId = profile.CompanyTaxId,
                addressLine1 = extras.Street,
                city = extras.City,
                postalCode = extras.PostalCode,
                email = "office@demo.example.com",
                phone = $"{extras.PhonePrefix} 00",
            },
            expected: null,
            cancellationToken);
    }

    private Task<Guid> CreateCustomerAsync(HttpClient client, DemoCustomer demoCustomer, int index, CancellationToken cancellationToken) =>
        CreatePartyAsync(client, "customer", demoCustomer.Name, demoCustomer.TaxId, index, cancellationToken);

    /// <summary>A customer or a supplier: a legal entity with an invented address of mail and a placeholder phone number.</summary>
    private async Task<Guid> CreatePartyAsync(HttpClient client, string entity, string name, string? taxId, int index, CancellationToken cancellationToken)
    {
        var data = new Dictionary<string, object>
        {
            ["name"] = name,
            ["kind"] = "legal",
            ["country"] = profile.Country,
            ["email"] = string.Create(CultureInfo.InvariantCulture, $"office@{entity}{index + 1}.example.com"),
            ["phone"] = string.Create(CultureInfo.InvariantCulture, $"{profile.Extras.PhonePrefix} {index + 1:00}"),
        };
        if (taxId is not null)
        {
            data["taxId"] = taxId;
        }

        var party = await PostAsync(client, $"/api/metadata/records/{entity}", new { data }, cancellationToken);
        return party.GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateProductAsync(HttpClient client, DemoProduct product, string name, CancellationToken cancellationToken)
    {
        var created = await PostAsync(
            client,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object>
                {
                    ["code"] = product.Code,
                    ["name"] = name,
                    ["kind"] = product.Kind,
                    ["unit"] = product.Unit,
                    ["vatRate"] = profile.VatRate,
                    ["isActive"] = true,
                },
            },
            cancellationToken);

        return created.GetProperty("id").GetGuid();
    }

    private static Task<JsonElement> ReceiveAsync(
        HttpClient client, Guid warehouse, Guid product, decimal quantity, decimal unitCost, DateOnly arrived, CancellationToken cancellationToken) =>
        PostAsync(
            client,
            "/api/inventory/receipts",
            new { warehouseId = warehouse, documentDate = Date(arrived), lines = new[] { new { productId = product, quantity = DecimalText.Format(quantity), unitCost = DecimalText.Format(unitCost) } } },
            cancellationToken);

    /// <summary>
    /// Fills the standard price types the company got when it was made: sale at the products' prices and wholesale below them, both from
    /// before the first invoice. Cost stays empty. The lists are found by kind, because their names follow the company's country.
    /// </summary>
    private async Task SetPricesAsync(HttpClient client, Dictionary<string, Guid> products, CancellationToken cancellationToken)
    {
        var validFrom = Date(Today().AddDays(-90));
        var lists = (await GetAsync(client, "/api/catalog/price-lists", cancellationToken)).EnumerateArray()
            .Where(list => list.GetProperty("standardKind").ValueKind == JsonValueKind.String)
            .ToDictionary(list => list.GetProperty("standardKind").GetString()!, list => list.GetProperty("id").GetGuid(), StringComparer.Ordinal);

        // The demo history starts 90 days back; a price from the past is refused unless the company allows it (GH #775), so the switch is on only while this runs.
        await SendAsync(client, HttpMethod.Put, "/api/catalog/price-settings", new { allowPastDates = true }, HttpStatusCode.OK, cancellationToken);
        try
        {
            foreach (var (kind, discount) in new[] { ("sale", 0m), ("wholesale", DemoPlan.WholesaleDiscountPercent) })
            {
                foreach (var product in DemoPlan.Products)
                {
                    var price = Math.Round(product.Price * (100 - discount) / 100m, 2, MidpointRounding.AwayFromZero);
                    await SendAsync(
                        client,
                        HttpMethod.Put,
                        $"/api/catalog/price-lists/{lists[kind]}/items",
                        new { productId = products[product.Code], unitPrice = DecimalText.Format(price), validFrom },
                        HttpStatusCode.OK,
                        cancellationToken);
                }
            }
        }
        finally
        {
            await SendAsync(client, HttpMethod.Put, "/api/catalog/price-settings", new { allowPastDates = false }, HttpStatusCode.OK, cancellationToken);
        }
    }

    /// <summary>Two draft customer orders: documents that wait to be invoiced, so the orders screen is not empty.</summary>
    private async Task CreateOrdersAsync(HttpClient client, DemoMasterData master, CancellationToken cancellationToken)
    {
        foreach (var order in DemoPlan.Orders)
        {
            await PostAsync(
                client,
                "/api/sales/orders",
                new
                {
                    customerId = master.Customers[order.Customer],
                    orderDate = Date(Today().AddDays(-order.DaysAgo)),
                    warehouseId = master.Warehouse,
                    lines = LinesOf(order.Lines, master),
                },
                cancellationToken);
        }
    }

    private static object[] LinesOf(IReadOnlyList<DemoLine> lines, DemoMasterData master) =>
        [.. lines.Select(line => new
        {
            productId = master.Products[line.Product],
            quantity = line.Quantity.ToString(CultureInfo.InvariantCulture),
            unitPrice = DecimalText.Format(PriceOf(line.Product)),
            discountPercent = "0",
        })];

    private static decimal PriceOf(string code) => DemoPlan.Products.Single(product => product.Code == code).Price;

    // The seeded company set no time zone, so its date is its country's (GH #53).
    private DateOnly Today() => CompanyTime.Today(clock.UtcNow, CompanyTime.DefaultZone(profile.Country));

    private async Task<IReadOnlyList<PostedInvoice>> CreateInvoicesAsync(HttpClient client, DemoMasterData master, CancellationToken cancellationToken)
    {
        var today = Today();
        var posted = new List<PostedInvoice>();
        foreach (var plan in DemoPlan.Invoices)
        {
            var issue = today.AddDays(-plan.DaysAgo);
            var created = await PostAsync(
                client,
                "/api/sales/invoices",
                new
                {
                    customerId = master.Customers[plan.Customer],
                    issueDate = Date(issue),
                    dueDate = Date(issue.AddDays(plan.DueDays)),
                    warehouseId = master.Warehouse,
                    lines = LinesOf(plan.Lines, master),
                },
                cancellationToken);

            var id = created.GetProperty("id").GetGuid();
            var invoice = await PostAndNumberAsync(client, $"/api/sales/invoices/{id}/post", new { }, cancellationToken);
            posted.Add(new PostedInvoice(plan, id, issue, Amount(invoice.GetProperty("gross")), invoice.GetProperty("lines")));
        }

        return posted;
    }

    private async Task CreatePaymentsAsync(HttpClient client, IReadOnlyList<PostedInvoice> invoices, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var invoice in invoices.Where(invoice => invoice.Plan.PaidPercent > 0))
        {
            await PostAsync(
                client,
                "/api/payments/payments",
                new
                {
                    invoiceId = invoice.Id,
                    amount = DecimalText.Format(invoice.Paid),
                    method = count++ % 3 == 2 ? "cash" : "bank",
                    paymentDate = Date(invoice.Issued.AddDays(invoice.Plan.PayAfterDays)),
                },
                cancellationToken);
        }

        LogUnallocatedSkipped(logger);
    }

    private async Task<Guid> CreateCreditNoteAsync(HttpClient client, DemoMasterData master, IReadOnlyList<PostedInvoice> invoices, CancellationToken cancellationToken)
    {
        var plan = DemoPlan.CreditNote;
        var target = invoices[plan.Invoice];
        var product = master.Products[plan.Product];
        var line = target.Lines.EnumerateArray().First(candidate => candidate.GetProperty("productId").GetGuid() == product).GetProperty("id").GetGuid();

        var note = await PostAsync(
            client,
            $"/api/sales/invoices/{target.Id}/credit-notes",
            new
            {
                issueDate = Date(Today().AddDays(-plan.DaysAgo)),
                lines = new[] { new { invoiceLineId = line, quantity = plan.Quantity.ToString(CultureInfo.InvariantCulture) } },
            },
            cancellationToken);

        var noteId = note.GetProperty("id").GetGuid();
        await PostAndNumberAsync(client, $"/api/sales/invoices/{noteId}/post", new { }, cancellationToken);
        return noteId;
    }

    /// <summary>
    /// The ledger posts from an event each document publishes, so the trial balance settles a moment after the last response. Balanced
    /// once is not settled (every entry balances alone), so the totals must also stop moving for three reads in a row.
    /// </summary>
    private static async Task WaitForLedgerAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var last = string.Empty;
        var steady = 0;
        for (var attempt = 0; attempt < 90; attempt++)
        {
            var balance = await GetAsync(client, "/api/ledger/trial-balance", cancellationToken);
            var raw = balance.GetRawText();
            var settled = balance.GetProperty("unresolvedPostingFailures").GetInt32() == 0
                && Amount(balance.GetProperty("totalDebit")) == Amount(balance.GetProperty("totalCredit"))
                && balance.GetProperty("rows").GetArrayLength() > 0;
            steady = settled && raw == last ? steady + 1 : 0;
            if (steady >= 3)
            {
                return;
            }

            last = raw;
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }

        throw new InvalidOperationException($"Demo seed: the ledger did not settle within 90s: {last}");
    }

    /// <summary>
    /// The numbers a reviewer expects on the reports page. A mismatch is a failure and not an expectation to adjust: either the seed
    /// wrote something else or a module changed how it calculates, and both are worth stopping for.
    /// </summary>
    private async Task CheckNumbersAsync(
        HttpClient client,
        DemoMasterData master,
        IReadOnlyList<PostedInvoice> invoices,
        Guid creditNote,
        CancellationToken cancellationToken)
    {
        // Every amount follows from the plan and the profile's VAT rate alone: a line's VAT is rounded to the cent the way a posted
        // line is, an invoice is the sum of its lines, a payment is its percentage of the invoice, and the credit note is one line.
        var credit = DemoPlan.CreditNote;
        var creditGross = Gross(credit.Quantity * PriceOf(credit.Product));
        var sold = DemoPlan.Products.ToDictionary(product => product.Code, product => 0m, StringComparer.Ordinal);

        foreach (var (index, invoice) in invoices.Index())
        {
            var plan = invoice.Plan;
            var expected = plan.Lines.Sum(line => Gross(line.Quantity * PriceOf(line.Product)));
            var credited = index == credit.Invoice ? creditGross : 0m;
            var label = string.Create(CultureInfo.InvariantCulture, $"invoice {index + 1}");

            Check($"{label} gross", expected, invoice.Gross);
            Check($"{label} net", plan.Lines.Sum(line => line.Quantity * PriceOf(line.Product)), Amount((await GetAsync(client, $"/api/sales/invoices/{invoice.Id}", cancellationToken)).GetProperty("net")));

            var receivable = await GetAsync(client, $"/api/payments/receivables/{invoice.Id}", cancellationToken);
            Check($"{label} credited", credited, Amount(receivable.GetProperty("credited")));
            Check($"{label} outstanding", expected - invoice.Paid - credited, Amount(receivable.GetProperty("outstanding")));

            foreach (var line in plan.Lines)
            {
                sold[line.Product] += line.Quantity;
            }
        }

        var note = await GetAsync(client, $"/api/sales/invoices/{creditNote}", cancellationToken);
        Check("credit note gross", creditGross, Amount(note.GetProperty("gross")));

        // The credit note brings its goods back; the transfer moves some to the second warehouse.
        sold[credit.Product] -= credit.Quantity;
        foreach (var product in DemoPlan.Products.Where(product => product.IsGoods))
        {
            var moved = DemoPlan.Transfer.Where(line => line.Product == product.Code).Sum(line => line.Quantity);
            Check($"{product.Code} stock", product.Stock - sold[product.Code] - moved, await BalanceAsync(client, master.Warehouse, master.Products[product.Code], cancellationToken));
            Check($"{product.Code} showroom stock", moved, await BalanceAsync(client, master.Showroom, master.Products[product.Code], cancellationToken));
        }
    }

    /// <summary>A line's net amount with the profile's VAT on it, rounded to the cent the way a posted line is.</summary>
    private decimal Gross(decimal net) => net + Vat(net);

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
    private static Task<JsonElement> PostAsync(
        HttpClient client,
        string path,
        object body,
        HttpStatusCode expected,
        CancellationToken cancellationToken) =>
        SendAsync(client, HttpMethod.Post, path, body, expected, cancellationToken);

    /// <summary>A JSON call with the antiforgery header. A null <paramref name="expected"/> accepts any success status.</summary>
    private static async Task<JsonElement> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object body,
        HttpStatusCode? expected,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("X-XSRF-TOKEN", await XsrfTokenAsync(client, cancellationToken));

        using var response = await client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (expected is null)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Demo seed: {path} answered {(int)response.StatusCode}: {Head(text)}");
            }
        }
        else
        {
            Expect(response.StatusCode, expected.Value, path, text);
        }

        return string.IsNullOrWhiteSpace(text) ? default : JsonSerializer.Deserialize<JsonElement>(text);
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

    private sealed record DemoMasterData(Guid Warehouse, Guid Showroom, IReadOnlyList<Guid> Customers, IReadOnlyDictionary<string, Guid> Products);

    /// <summary>A posted invoice: its plan, id, issue date, gross total as the server calculated it, and its lines as posted.</summary>
    private sealed record PostedInvoice(DemoInvoice Plan, Guid Id, DateOnly Issued, decimal Gross, JsonElement Lines)
    {
        /// <summary>What the plan pays on it: its percentage of the gross, to the cent.</summary>
        public decimal Paid => Math.Round(Gross * Plan.PaidPercent / 100m, 2, MidpointRounding.AwayFromZero);
    }
}
