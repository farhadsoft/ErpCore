using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// A bound entity is authorized by its module's permission: the Warehouse role writes the catalog, so it creates a product, but it holds
/// no <c>metadata.records.write</c>, so a company-owned entity stays closed to it.
/// </summary>
public sealed class BoundPermissionTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"bound-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_warehouse_member_writes_the_catalog_but_not_a_company_owned_entity()
    {
        var email = $"warehouse-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(email, ["Warehouse"])).StatusCode);
        await _harness.AcceptInvitationAsync(email);

        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);

        var product = await BffHarness.PostJsonAsync(
            browser,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = "P-1",
                    ["name"] = "Widget",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.Equal(HttpStatusCode.Created, product.StatusCode);
        Assert.Equal("P-1", (await product.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data").GetProperty("code").GetString());

        var contract = await BffHarness.PostJsonAsync(
            browser,
            "/api/metadata/records/x_contract",
            new { data = new Dictionary<string, object?> { ["x_name"] = "Acme" } });
        Assert.Equal(HttpStatusCode.Forbidden, contract.StatusCode);
    }
}
