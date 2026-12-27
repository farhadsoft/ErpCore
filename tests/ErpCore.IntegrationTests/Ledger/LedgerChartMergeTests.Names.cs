using System.Net;
using System.Reflection;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// GH #816: an Azerbaijani company's accounts carry the official Azerbaijani names, and a company that got them in English is renamed
/// once. A name anyone chose is kept.
/// </summary>
public sealed partial class LedgerChartMergeTests
{
    /// <summary>The names of the Chart of Accounts in the Ministry of Finance rules Q-15 of 09.12.2019.</summary>
    private static readonly string[] OfficialAzNames =
    [
        "205=Mallar",
        "211=Alıcılar və sifarişçilərin qısamüddətli debitor borcları",
        "221=Kassa",
        "223=Bank hesablaşma hesabları",
        "521=Vergi öhdəlikləri",
        "531=Malsatan və podratçılara qısamüddətli kreditor borcları",
        "601=Satış",
        "701=Satışın maya dəyəri üzrə xərclər",
    ];

    [Fact]
    public async Task A_new_azerbaijani_company_gets_the_official_names()
    {
        await using var company = await CompanyAsync();

        await InvokeAsync(CashPayment(company));

        var names = await StringsAsync(company, "SELECT code || '=' || name FROM ledger.accounts");
        Assert.Subset(names.ToHashSet(StringComparer.Ordinal), OfficialAzNames.ToHashSet(StringComparer.Ordinal));
        Assert.Empty(await UnsettledAsync(company));
    }

    [Fact]
    public async Task An_azerbaijani_payment_is_described_in_azerbaijani_without_its_id()
    {
        await using var company = await CompanyAsync();
        var payment = CashPayment(company);

        await InvokeAsync(payment);

        // The invoice id is not a posted invoice of this company, so the text carries no number, and no id.
        var texts = await StringsAsync(company, "SELECT description FROM ledger.journal_entries");
        Assert.Equal("Ödəniş (nağd)", Assert.Single(texts));
    }

    [Fact]
    public async Task A_payment_of_a_posted_invoice_names_its_number()
    {
        await using var company = await CompanyAsync("PL", "PLN");
        var warehouse = await company.CreateWarehouseAsync();
        var customer = await company.CreateCustomerAsync();
        var product = await company.CreateProductAsync();
        await company.TrackedAsync(() => company.ReceiveAsync(warehouse, product, 5m, 10.00m));
        var draft = await company.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        JsonElement invoice = default;
        await company.TrackedAsync(async () => invoice = await company.PostAndReadAsync(draft));

        HttpResponseMessage? paid = null;
        await company.TrackedAsync(async () => paid = await company.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = draft, amount = "24.60", method = "cash", paymentDate = company.Today }));
        Assert.True(paid!.StatusCode == HttpStatusCode.Created, await paid.Content.ReadAsStringAsync(Ct));

        var texts = await StringsAsync(company, "SELECT description FROM ledger.journal_entries WHERE source_type = 'payments.payment'");
        Assert.Equal($"Payment, invoice {invoice.GetProperty("number").GetString()} (cash)", Assert.Single(texts));
    }

    [Fact]
    public async Task An_azerbaijani_reversal_is_described_in_azerbaijani()
    {
        await using var company = await CompanyAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync(vatRate: "18");
        await company.TrackedAsync(() => company.ReceiveAsync(warehouse, product, 5m, 10.00m));
        var draft = await company.DraftAsync(await company.CreateCustomerAsync(), warehouse, product, 1m, 20.00m, company.Today);
        JsonElement invoice = default;
        await company.TrackedAsync(async () => invoice = await company.PostAndReadAsync(draft));
        var entry = Assert.Single(await StringsAsync(company, "SELECT id::text FROM ledger.journal_entries WHERE source_type = 'sales.invoice'"));

        var reversed = await company.PostJsonAsync($"/api/ledger/entries/{entry}/reverse", new { date = company.Today });
        Assert.True(reversed.StatusCode == HttpStatusCode.OK, await reversed.Content.ReadAsStringAsync(Ct));

        var texts = await StringsAsync(company, "SELECT description FROM ledger.journal_entries WHERE reverses_entry_id IS NOT NULL");
        Assert.Equal($"Storno: Satış qaiməsi {invoice.GetProperty("number").GetString()}", Assert.Single(texts));
    }

    /// <summary>The invoice id is not a posted invoice of this company, so the texts carry no number, and still no id.</summary>
    [Theory]
    [InlineData("AZ", "AZN", "cash", "Ödəniş (nağd)", "Pul qaytarılması (nağd)", "Storno")]
    [InlineData("AZ", "AZN", "card", "Ödəniş (kart)", "Pul qaytarılması (kart)", "Storno")]
    [InlineData("PL", "PLN", "card", "Payment (card)", "Money returned (card)", "Reversal")]
    public async Task Money_taken_given_back_and_undone_is_described_in_the_companys_language(
        string country, string currency, string method, string paid, string returned, string undone)
    {
        await using var company = await CompanyAsync(country, currency);
        var (invoice, day) = (Guid.CreateVersion7(), new DateOnly(2026, 12, 10));
        var amount = new Money(50.00m, new Currency(currency));
        var payment = new PaymentRecorded(Guid.CreateVersion7(), company.Tenant, invoice, day, method, amount, null);
        var refund = new PaymentRefunded(Guid.CreateVersion7(), company.Tenant, invoice, day, method, amount, null);

        await InvokeAsync(payment);
        await InvokeAsync(refund);
        await InvokeAsync(new RefundReversed(Guid.CreateVersion7(), company.Tenant, refund.RefundId, invoice, day, method, amount, null));
        await InvokeAsync(new PaymentReversed(Guid.CreateVersion7(), company.Tenant, payment.PaymentId, invoice, day, method, amount, null));

        var texts = await StringsAsync(company, "SELECT source_type || '=' || description FROM ledger.journal_entries");
        Assert.Equal(
            [
                $"payments.payment={paid}",
                $"payments.payment_reversal={undone}: {paid}",
                $"payments.refund={returned}",
                $"payments.refund_reversal={undone}: {returned}",
            ],
            texts.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("PL", "PLN", "pl")]
    [InlineData("UA", "UAH", "ua")]
    [InlineData("DE", "EUR", "de-skr03")]
    public async Task Another_countrys_chart_keeps_its_template_names(string country, string currency, string file)
    {
        await using var company = await CompanyAsync(country, currency);

        await InvokeAsync(new PaymentRecorded(
            Guid.CreateVersion7(),
            company.Tenant,
            Guid.CreateVersion7(),
            new DateOnly(2026, 12, 10),
            "cash",
            new Money(50.00m, new Currency(currency)),
            null));

        using var stream = Assembly.Load("ErpCore.Modules.Ledger").GetManifestResourceStream($"charts/{file}.json")!;
        using var template = await JsonDocument.ParseAsync(stream, cancellationToken: Ct);
        var english = template.RootElement.GetProperty("accounts").EnumerateArray()
            .Select(account => $"{account.GetProperty("code").GetString()}={account.GetProperty("name").GetProperty("en").GetString()}")
            .Order(StringComparer.Ordinal);
        var names = await StringsAsync(company, "SELECT code || '=' || name FROM ledger.accounts");
        Assert.Equal(english, names.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_english_default_is_renamed_once_and_a_chosen_name_is_kept()
    {
        await using var company = await CompanyAsync();
        await InvokeAsync(CashPayment(company));
        await AsBeforeTheColumnAsync(company, "211", "Settlements with customers");
        await AsBeforeTheColumnAsync(company, "221", "Cash");
        await AsBeforeTheColumnAsync(company, "223", "Əsas bank");
        await AsBeforeTheColumnAsync(company, "701", "Cost of sales");
        var entries = await StringsAsync(company, "SELECT id::text || description FROM ledger.journal_entries");

        await InvokeAsync(CashPayment(company));

        Assert.Equal("Alıcılar və sifarişçilərin qısamüddətli debitor borcları", await NameAsync(company, "211"));
        Assert.Equal("Kassa", await NameAsync(company, "221"));
        Assert.Equal("Əsas bank", await NameAsync(company, "223"));
        Assert.Equal("Satışın maya dəyəri üzrə xərclər", await NameAsync(company, "701"));
        Assert.Empty(await UnsettledAsync(company));
        Assert.Subset(
            (await StringsAsync(company, "SELECT id::text || description FROM ledger.journal_entries")).ToHashSet(StringComparer.Ordinal),
            entries.ToHashSet(StringComparer.Ordinal));

        await UpdateAccountAsync(company, "221", "Cash", isActive: true);
        await InvokeAsync(CashPayment(company));

        Assert.Equal("Cash", await NameAsync(company, "221"));
    }

    [Fact]
    public async Task A_name_chosen_before_the_next_posting_is_kept()
    {
        await using var company = await CompanyAsync();
        await InvokeAsync(CashPayment(company));
        await AsBeforeTheColumnAsync(company, "221", "Till");

        await UpdateAccountAsync(company, "221", "Cash", isActive: true);
        await InvokeAsync(CashPayment(company));

        Assert.Equal("Cash", await NameAsync(company, "221"));
    }

    [Fact]
    public async Task Switching_an_account_off_and_on_does_not_settle_its_name()
    {
        await using var company = await CompanyAsync();
        await InvokeAsync(CashPayment(company));
        await AsBeforeTheColumnAsync(company, "221", "Cash");

        await UpdateAccountAsync(company, "221", "Cash", isActive: false);
        await UpdateAccountAsync(company, "221", "Cash", isActive: true);

        Assert.Equal(["221"], await UnsettledAsync(company));
        await InvokeAsync(CashPayment(company));
        Assert.Equal("Kassa", await NameAsync(company, "221"));
    }

    [Fact]
    public async Task An_account_made_by_hand_keeps_an_english_template_name()
    {
        await using var company = await CompanyAsync();
        await CreateAccountAsync(company, "205", "Goods", "asset");

        await InvokeAsync(CashPayment(company));

        Assert.Equal("Goods", await NameAsync(company, "205"));
    }

    [Fact]
    public async Task A_refused_posting_renames_nothing()
    {
        await using var company = await CompanyAsync();
        await CreateAccountAsync(company, "221", "Seyf", "asset");
        await CreateAccountAsync(company, "211", "Settlements with customers", "asset");
        await AsBeforeTheColumnAsync(company, "211", "Settlements with customers");

        await InvokeAsync(CashPayment(company));

        Assert.Equal(["ledger.role_unmapped"], await StringsAsync(company, "SELECT error_code FROM ledger.posting_failures"));
        Assert.Equal("Settlements with customers", await NameAsync(company, "211"));
        Assert.Equal(["211"], await UnsettledAsync(company));
    }

    [Fact]
    public async Task One_companys_posting_renames_no_other_companys_account()
    {
        await using var other = await CompanyAsync();
        await InvokeAsync(CashPayment(other));
        await AsBeforeTheColumnAsync(other, "221", "Cash");
        await using var company = await CompanyAsync();
        await InvokeAsync(CashPayment(company));
        await AsBeforeTheColumnAsync(company, "221", "Cash");

        await InvokeAsync(CashPayment(company));

        Assert.Equal("Kassa", await NameAsync(company, "221"));
        Assert.Equal("Cash", await NameAsync(other, "221"));
        Assert.Equal(["221"], await UnsettledAsync(other));
    }

    private static async Task UpdateAccountAsync(SalesHarness company, string code, string name, bool isActive)
    {
        var updated = await company.PutJsonAsync($"/api/ledger/accounts/{code}", new { name, isActive });
        Assert.True(updated.StatusCode == HttpStatusCode.OK, await updated.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>Leaves an account as a row written before the column existed: the given name, not settled.</summary>
    private async Task AsBeforeTheColumnAsync(SalesHarness company, string code, string name)
    {
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE ledger.accounts SET name = '{name}', name_settled = false WHERE tenant_id = '{company.Tenant.Value}' AND code = '{code}'",
            Ct);
    }

    private async Task<string> NameAsync(SalesHarness company, string code) =>
        (await StringsAsync(company, $"SELECT name FROM ledger.accounts WHERE code = '{code}'")).Single();

    private async Task<List<string>> UnsettledAsync(SalesHarness company) =>
        await StringsAsync(company, "SELECT code FROM ledger.accounts WHERE NOT name_settled");
}
