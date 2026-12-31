using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// The company profile through the API: the Admin writes the address and uploads a logo, every member reads what a document will
/// print, and a member without <c>identity.company.manage</c> may change neither.
/// </summary>
public sealed class CompanyProfileTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    // A real 1×1 PNG: the signature and chunk structure are what the sanitizer walks; the pixels are never decoded.
    private const string OnePixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    private BffHarness _harness = null!;

    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"company-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Seller Sp. z o.o.");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_admin_sets_the_company_address_and_logo_and_a_member_reads_them()
    {
        var update = await _harness.PutJsonAsync(
            "/api/identity/company",
            new
            {
                name = "Seller Sp. z o.o.",
                taxId = "1111111111",
                addressLine1 = "ul. Prosta 1",
                addressLine2 = "lokal 2",
                city = "Warszawa",
                postalCode = "00-001",
                email = "billing@seller.example",
                phone = "+48 22 000 00 00",
            });
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);

        var profile = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct);
        Assert.Equal("Seller Sp. z o.o.", profile.GetProperty("name").GetString());
        Assert.Equal("1111111111", profile.GetProperty("taxId").GetString());
        Assert.Equal("ul. Prosta 1", profile.GetProperty("addressLine1").GetString());
        Assert.Equal("lokal 2", profile.GetProperty("addressLine2").GetString());
        Assert.Equal("Warszawa", profile.GetProperty("city").GetString());
        Assert.Equal("00-001", profile.GetProperty("postalCode").GetString());
        Assert.Equal("billing@seller.example", profile.GetProperty("email").GetString());
        Assert.Equal("+48 22 000 00 00", profile.GetProperty("phone").GetString());
        Assert.False(profile.GetProperty("hasLogo").GetBoolean());

        var logo = await PutLogoAsync(_harness.Client, Convert.FromBase64String(OnePixelPng), "logo.txt", "text/plain");
        Assert.Equal(HttpStatusCode.NoContent, logo.StatusCode);

        var withLogo = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct);
        Assert.True(withLogo.GetProperty("hasLogo").GetBoolean());

        // The stored content type comes from the signature, not from the request's text/plain.
        var stored = await StoredLogoAsync();
        Assert.EndsWith(".png", stored.Path, StringComparison.Ordinal);
        Assert.Equal("image/png", stored.ContentType);
    }

    [Theory]
    [InlineData("ul. Prosta 1", null, null, null)]
    [InlineData(null, "lokal 2", "Warszawa", "00-001")]
    public async Task A_half_address_is_read_back_as_stored_and_no_document_prints_it(
        string? addressLine1,
        string? addressLine2,
        string? city,
        string? postalCode)
    {
        var update = await _harness.PutJsonAsync(
            "/api/identity/company",
            new { name = "Seller Sp. z o.o.", addressLine1, addressLine2, city, postalCode });
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);

        // The settings form sends back what it reads, so a field this answer leaves out is cleared by the next save (GH #284).
        var read = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct);
        Assert.Equal(addressLine1, read.GetProperty("addressLine1").GetString());
        Assert.Equal(addressLine2, read.GetProperty("addressLine2").GetString());
        Assert.Equal(city, read.GetProperty("city").GetString());
        Assert.Equal(postalCode, read.GetProperty("postalCode").GetString());

        // Documents take the address from this query: a whole block or none.
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _tenant;
        var printed = await scope.ServiceProvider.GetRequiredService<ITenantProfileQuery>().GetCurrentAsync(Ct);
        Assert.NotNull(printed);
        Assert.Null(printed.Address);
    }

    /// <summary>
    /// Settings shows the currency the ledger and the reports use (GH #769), and the web asks the country to offer the print forms
    /// (decision 154). Two companies that differ in both, so neither a constant nor another company's row passes; a profile save
    /// that names them changes nothing.
    /// </summary>
    [Fact]
    public async Task The_company_answers_its_own_country_and_base_currency_and_a_save_cannot_change_them()
    {
        var other = $"company-az-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(other, "Satici MMC", country: "AZ", currency: "AZN");
        await _harness.ConfirmAsync(other);
        using var otherBrowser = _harness.NewBrowser();
        await BffHarness.LoginAsync(otherBrowser, other);

        Assert.Equal(("PL", "PLN"), await CountryAndCurrencyAsync(_harness.Client));
        Assert.Equal(("AZ", "AZN"), await CountryAndCurrencyAsync(otherBrowser));

        var update = await _harness.PutJsonAsync(
            "/api/identity/company",
            new { name = "Seller Sp. z o.o.", countryCode = "AZ", baseCurrency = "EUR" });
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        Assert.Equal(("PL", "PLN"), await CountryAndCurrencyAsync(_harness.Client));
    }

    private static async Task<(string? Country, string? Currency)> CountryAndCurrencyAsync(HttpClient client)
    {
        var profile = await client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct);
        return (profile.GetProperty("countryCode").GetString(), profile.GetProperty("baseCurrency").GetString());
    }

    [Fact]
    public async Task A_sales_member_reads_the_company_but_cannot_change_it()
    {
        var invited = $"sales-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(invited);

        var member = _harness.NewBrowser();
        await BffHarness.LoginAsync(member, invited);

        var read = await member.GetAsync("/api/identity/company", Ct);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("PL", (await read.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("countryCode").GetString());

        var update = await BffHarness.PutJsonAsync(member, "/api/identity/company", new { name = "Not mine" });
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);

        var logo = await PutLogoAsync(member, Convert.FromBase64String(OnePixelPng), "logo.png", "image/png");
        Assert.Equal(HttpStatusCode.Forbidden, logo.StatusCode);
    }

    [Fact]
    public async Task A_tax_id_longer_than_a_document_column_is_refused()
    {
        // identity.tenants.tax_id is varchar(50), but sales.invoices.seller_tax_id and parties.tax_id are varchar(20): accepting a
        // longer id here would fail every later posting with a database error instead of a Result.
        var refused = await _harness.PutJsonAsync(
            "/api/identity/company",
            new { name = "Seller Sp. z o.o.", taxId = new string('9', 21) });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("identity.company_invalid", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_company_name_with_a_line_break_is_refused_as_at_sign_up()
    {
        var refused = await _harness.PutJsonAsync("/api/identity/company", new { name = "Seller\nSp. z o.o." });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("identity.company_invalid", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task An_oversized_logo_is_refused_before_it_is_stored()
    {
        var bytes = new byte[(512 * 1024) + 1];
        Convert.FromBase64String(OnePixelPng).CopyTo(bytes, 0);

        var response = await PutLogoAsync(_harness.Client, bytes, "logo.png", "image/png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("identity.logo_too_large", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_logo_whose_header_declares_more_pixels_than_the_cap_is_refused_before_it_is_stored()
    {
        // The one-pixel PNG with its IHDR width and height (bytes 16-23) set to 30000: a small file that declares a huge bitmap.
        var bytes = Convert.FromBase64String(OnePixelPng);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), 30_000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), 30_000);

        var response = await PutLogoAsync(_harness.Client, bytes, "logo.png", "image/png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("identity.logo_dimensions", problem.GetProperty("code").GetString());
    }

    private static async Task<HttpResponseMessage> PutLogoAsync(HttpClient client, byte[] bytes, string fileName, string contentType)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/identity/company/logo")
        {
            Content = new MultipartFormDataContent
            {
                { new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue(contentType) } }, "file", fileName },
            },
        };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(client));
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<(string Path, string ContentType)> StoredLogoAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT logo_path, logo_content_type FROM identity.tenants WHERE id = @tenant",
            owner);
        command.Parameters.AddWithValue("tenant", _tenant.Value);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return (reader.GetString(0), reader.GetString(1));
    }
}
