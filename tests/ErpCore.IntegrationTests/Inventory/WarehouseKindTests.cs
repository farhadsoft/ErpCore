using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>A warehouse is a warehouse or a shop (ERPCO-490); the kind only labels it.</summary>
public sealed class WarehouseKindTests(PostgresFixture postgres, SharedHost host) : IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_kind_is_warehouse_unless_said_and_a_change_that_does_not_say_keeps_it()
    {
        var company = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "kind");
        await company.InitializeAsync();
        await using var _ = company;

        var plain = await company.CreateWarehouseAsync("MAIN");
        var shop = await LocationScopeSetup.CreatedAsync(
            company.Client, "/api/inventory/warehouses", new { code = "SHOP", name = "Shop", isActive = true, kind = "shop" });
        Assert.Equal(("warehouse", "shop"), (await KindAsync(company, plain), await KindAsync(company, shop)));

        // A client that does not know the kind saves the warehouse as it did before.
        var renamed = await company.PutJsonAsync($"/api/inventory/warehouses/{shop}", new { code = "SHOP", name = "Corner shop", isActive = true });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal("shop", await KindAsync(company, shop));

        var changed = await company.PutJsonAsync(
            $"/api/inventory/warehouses/{shop}", new { code = "SHOP", name = "Corner shop", isActive = true, kind = "warehouse" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("warehouse", await KindAsync(company, shop));

        var export = await company.Client.GetStringAsync("/api/inventory/warehouses/export?format=csv", Ct);
        Assert.Contains("Active,Kind", export, StringComparison.Ordinal);

        object[] refused =
        [
            new { code = "BAD", name = "Bad", isActive = true, kind = "till" },
            new { code = "", name = "Numbered", isActive = true, kind = "Shop" },
        ];
        foreach (var body in refused)
        {
            var response = await company.PostJsonAsync("/api/inventory/warehouses", body);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("inventory.warehouse_invalid", problem.GetProperty("code").GetString());
            Assert.True(problem.GetProperty("errors").TryGetProperty("/kind", out var _));
        }

        var update = await company.PutJsonAsync(
            $"/api/inventory/warehouses/{plain}", new { code = "MAIN", name = "Main", isActive = true, kind = "" });
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
    }

    private static async Task<string?> KindAsync(SalesHarness company, Guid warehouse)
    {
        var listed = await company.Client.GetFromJsonAsync<JsonElement>("/api/inventory/warehouses", Ct);
        return listed.EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == warehouse).GetProperty("kind").GetString();
    }
}
