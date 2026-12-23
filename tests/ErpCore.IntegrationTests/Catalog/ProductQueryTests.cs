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
