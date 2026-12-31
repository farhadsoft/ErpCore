using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// <c>IProductQuery.GetAsync</c> as inventory and sales call it: the product of the current company, and null for another company's
/// product, because the read runs under the same row-level policy as the rest of the catalog.
/// </summary>
public sealed class ProductQueryTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;
    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"product-query-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_goods_product_is_read_and_another_companys_is_null()
    {
        var id = await CreateProductAsync("Widget", "goods");

        var found = await ReadAsync(_tenant, id);
        Assert.NotNull(found);
        Assert.Equal("Widget", found.Name);
        Assert.Equal(ProductKinds.Goods, found.Kind);
        Assert.Equal("C62", found.UnitCode);
        Assert.Equal("23", found.VatRateCode);
        Assert.True(found.IsActive);

        // The row exists; the second company's session simply cannot see it.
        Assert.Null(await ReadAsync(TenantId.New(), id));
    }

    [Fact]
    public async Task A_service_product_is_read_as_a_service()
    {
        var id = await CreateProductAsync("Assembly", "service");

        Assert.Equal(ProductKinds.Service, (await ReadAsync(_tenant, id))?.Kind);
    }

    [Fact]
    public async Task Unit_codes_are_read_for_the_current_company_only()
    {
        var id = await CreateProductAsync("Widget", "goods");

        var found = await UnitsAsync(_tenant, [id, Guid.NewGuid()]);
        Assert.Equal("C62", Assert.Single(found).Value);
        Assert.Empty(await UnitsAsync(TenantId.New(), [id]));
    }

    [Fact]
    public async Task Goods_are_read_in_parts_by_code_without_services_and_without_what_is_no_longer_sold()
    {
        await CreateProductAsync("Cable", "goods");
        await CreateProductAsync("Adapter", "goods");
        await CreateProductAsync("Box", "goods");
        await CreateProductAsync("Work", "service");
        var (inactive, marked) = (await CreateProductAsync("Inactive", "goods"), await CreateProductAsync("Marked", "goods"));
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE catalog.products SET is_active = false WHERE id = '{inactive}'", Ct);
            await TestDatabase.ExecuteAsync(owner, $"UPDATE catalog.products SET deletion_marked = true WHERE id = '{marked}'", Ct);
        }

        Assert.Equal("3: Adapter, Box", await GoodsAsync(_tenant, 0, 2));
        Assert.Equal("3: Cable", await GoodsAsync(_tenant, 2, 2));
        Assert.Equal("3: ", await GoodsAsync(_tenant, 0, 0));
        Assert.Equal("0: ", await GoodsAsync(TenantId.New(), 0, 2));
    }

    private async Task<string> GoodsAsync(TenantId tenant, int skip, int take)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        var page = await scope.ServiceProvider.GetRequiredService<IProductQuery>().GoodsAsync(skip, take, Ct);
        return $"{page.Total}: {string.Join(", ", page.Goods.Select(product => product.Name))}";
    }

    private async Task<IReadOnlyDictionary<Guid, string>> UnitsAsync(TenantId tenant, Guid[] ids)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        return await scope.ServiceProvider.GetRequiredService<IProductQuery>().GetUnitCodesAsync(ids, Ct);
    }

    private async Task<ProductInfo?> ReadAsync(TenantId tenant, Guid id)
    {
        // The host's own scope with the company published, exactly as a request resolves it: the same context, naming convention
        // and tenant interceptor, so the read is subject to the table's row-level policy.
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        return await scope.ServiceProvider.GetRequiredService<IProductQuery>().GetAsync(id, Ct);
    }

    private async Task<Guid> CreateProductAsync(string name, string kind)
    {
        var response = await _harness.PostJsonAsync(
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = name[..1].ToUpperInvariant(),
                    ["name"] = name,
                    ["kind"] = kind,
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
