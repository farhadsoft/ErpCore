using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;
using Wolverine.Tracking;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// One company with a warehouse, a customer and a product, and the calls the sales tests need: create a draft invoice, post it,
/// read a balance. The harness owns the <see cref="BffHarness"/> and signs a fresh admin in, so every test class starts from an empty
/// company.
/// </summary>
internal sealed class SalesHarness : IAsyncDisposable
{
    private readonly BffHarness _handler;

    private readonly bool _ownsHandler;

    private readonly string _prefix;

    private readonly string _country;

    private readonly string _currency;

    private readonly string? _taxId;

    private HttpClient? _client;

    public SalesHarness(
        PostgresFixture postgres,
        string prefix,
        IReadOnlyDictionary<string, string?>? settings = null,
        string country = "PL",
        string currency = "PLN",
        string? taxId = "1111111111")
        : this(new BffHarness(postgres, settings), ownsHandler: true, prefix, country, currency, taxId)
    {
    }

    private SalesHarness(BffHarness handler, bool ownsHandler, string prefix, string country, string currency, string? taxId)
    {
        _handler = handler;
        _ownsHandler = ownsHandler;
        _prefix = prefix;
        _country = country;
        _currency = currency;
        _taxId = taxId;
    }

    /// <summary>
    /// A fresh company on a host the class already booted (<see cref="ErpCore.IntegrationTests.Auth.SharedHost"/>): the harness gets a
    /// browser of its own, signed in to the new company, and never disposes the shared host. A Fact that asserts company-wide totals
    /// or changes company settings uses this instead of a host of its own.
    /// </summary>
    public static SalesHarness OnHost(
        BffHarness handler,
        string prefix,
        string country = "PL",
        string currency = "PLN",
        string? taxId = "1111111111") =>
        new(handler, ownsHandler: false, prefix, country, currency, taxId);

    private string _admin = string.Empty;

    public BffHarness Handler => _handler;

    public TenantId Tenant { get; private set; }

    /// <summary>
    /// The company's date on the host's clock, in its country's zone, as the API writes it. The UTC date is a day behind it between
    /// midnight and one or two o'clock in Warsaw. Not for a test that gives the company another time zone.
    /// </summary>
    public string Today => TodayPlus(0);

    public string TodayPlus(int days) =>
        CompanyTime.Today(_handler.Clock.UtcNow, CompanyTime.DefaultZone(_country))
            .AddDays(days)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public HttpClient Client => _client ?? throw new InvalidOperationException("The harness has not been initialized.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (_ownsHandler)
        {
            await _handler.InitializeAsync();
            _client = _handler.Client;
        }
        else
        {
            _client = _handler.NewBrowser();
        }

        var admin = $"{_prefix}-{Guid.NewGuid():N}@example.com";
        Tenant = await _handler.SignUpAsync(admin, "Acme", country: _country, currency: _currency, taxId: _taxId);
        await _handler.ConfirmAsync(admin);
        await BffHarness.LoginAsync(Client, admin);
        _admin = admin;
    }

    /// <summary>Signs the administrator in again, for a test that moved the clock past the session's expiry.</summary>
    public Task SignInAgainAsync() => BffHarness.LoginAsync(Client, _admin);

    public async ValueTask DisposeAsync()
    {
        if (_ownsHandler)
        {
            await _handler.DisposeAsync();
            return;
        }

        _client?.Dispose();
    }

    /// <summary>A state change in this company's browser, with the antiforgery token.</summary>
    public Task<HttpResponseMessage> PostJsonAsync(string path, object body) => BffHarness.PostJsonAsync(Client, path, body);

    /// <summary>The same for a PUT, in this company's browser.</summary>
    public Task<HttpResponseMessage> PutJsonAsync(string path, object body) => BffHarness.PutJsonAsync(Client, path, body);

    public async Task<Guid> CreateWarehouseAsync(string code = "MAIN")
    {
        var response = await BffHarness.PostJsonAsync(Client, "/api/inventory/warehouses", new { code, name = $"Warehouse {code}", isActive = true });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    public async Task<Guid> CreateCustomerAsync(string name = "Acme Sp. z o.o.", string taxId = "1111111111", string? email = null)
    {
        var data = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["kind"] = "legal",
            ["country"] = "PL",
            ["taxId"] = taxId,
        };
        if (email is not null)
        {
            // Only present when the caller means it: the metadata validator refuses a null where it expects a string.
            data["email"] = email;
        }

        var response = await BffHarness.PostJsonAsync(Client, "/api/metadata/records/customer", new { data });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    public async Task<Guid> CreateProductAsync(string code = "P-1", string kind = "goods", string vatRate = "23")
    {
        var response = await BffHarness.PostJsonAsync(Client,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["name"] = "Widget",
                    ["kind"] = kind,
                    ["unit"] = "C62",
                    ["vatRate"] = vatRate,
                    ["isActive"] = true,
                },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>
    /// Goods received before any date a test sells them on, unless <paramref name="date"/> says otherwise: an invoice's goods leave
    /// on its date (GH #889). A test that reads stock by day or sets the money start date names the day.
    /// </summary>
    public async Task ReceiveAsync(Guid warehouse, Guid product, decimal quantity, decimal unitCost, string? date = null)
    {
        var response = await BffHarness.PostJsonAsync(Client,
            "/api/inventory/receipts",
            new
            {
                warehouseId = warehouse,
                documentDate = date ?? "2026-01-01",
                lines = new[] { new { productId = product, quantity = Text(quantity), unitCost = Text(unitCost) } },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    public Task<HttpResponseMessage> DraftInvoiceAsync(
        Guid customer,
        Guid warehouse,
        Guid product,
        decimal quantity,
        decimal unitPrice,
        string issueDate = "2026-11-28",
        string? saleDate = null,
        string? exemptionBasis = null) =>
        BffHarness.PostJsonAsync(Client,
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate,
                saleDate,
                warehouseId = warehouse,
                exemptionBasis,
                lines = new[] { new { productId = product, quantity = Text(quantity), unitPrice = Text(unitPrice), discountPercent = "0" } },
            });

    /// <summary>Creates a draft invoice and returns its id, failing the test when the draft was refused.</summary>
    public async Task<Guid> DraftAsync(
        Guid customer,
        Guid warehouse,
        Guid product,
        decimal quantity,
        decimal unitPrice,
        string issueDate = "2026-11-28",
        string? saleDate = null,
        string? exemptionBasis = null)
    {
        var response = await DraftInvoiceAsync(customer, warehouse, product, quantity, unitPrice, issueDate, saleDate, exemptionBasis);
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"the draft was refused: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    public Task<HttpResponseMessage> PostAsync(Guid invoiceId) => BffHarness.PostJsonAsync(Client, $"/api/sales/invoices/{invoiceId}/post", new { });

    /// <summary>
    /// Runs the action inside a tracked Wolverine session: it returns once every message the action caused has been handled, so a
    /// test reads the ledger instead of polling it.
    /// </summary>
    public Task<ITrackedSession> TrackedAsync(Func<Task> action, bool assertOnTimeout = true) =>
        Handler.TrackedAsync(action, assertOnTimeout);

    public async Task<JsonElement> PostAndReadAsync(Guid invoiceId)
    {
        var response = await PostAsync(invoiceId);
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"the posting was refused: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    public async Task<decimal> StockAsync(Guid warehouse, Guid product)
    {
        var balance = await Client.GetFromJsonAsync<JsonElement>($"/api/inventory/balances?warehouseId={warehouse}&productId={product}", Ct);
        return Amount(balance.GetProperty("quantity"));
    }

    /// <summary>An amount on the wire is a decimal string, never a JSON number.</summary>
    public static decimal Amount(JsonElement element)
    {
        Assert.Equal(JsonValueKind.String, element.ValueKind);
        return decimal.Parse(
            element.GetString()!,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture);
    }

    public static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    public static async Task<string?> CodeOf(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }
}
