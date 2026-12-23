using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Inventory.Application;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Tests;

public sealed class CostAccessTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, "inventory.read", "inventory.write", "inventory.settings.manage")]
    [InlineData(true, "inventory.cost.read")]
    [InlineData(true, "*")]
    public async Task Cost_needs_its_own_permission(bool expected, params string[] permissions) =>
        Assert.Equal(expected, await Cost(new Resolver(new TenantAccess(true, permissions))).CanReadAsync(Ct));

    [Fact]
    public async Task A_disabled_member_and_a_request_without_a_company_see_no_cost()
    {
        var disabled = new Resolver(new TenantAccess(false, ["*"]));
        Assert.False(await Cost(disabled).CanReadAsync(Ct));

        var admin = new Resolver(new TenantAccess(true, ["*"]));
        Assert.False(await new CostAccess(admin, new TenantContext { UserId = Guid.NewGuid() }).CanReadAsync(Ct));
    }

    [Fact]
    public async Task One_request_asks_once()
    {
        var resolver = new Resolver(new TenantAccess(true, ["inventory.cost.read"]));
        var cost = Cost(resolver);

        Assert.True(await cost.CanReadAsync(Ct));
        Assert.True(await cost.CanReadAsync(Ct));

        Assert.Equal(1, resolver.Asked);
    }

    private static CostAccess Cost(Resolver resolver) =>
        new(resolver, new TenantContext { Current = TenantId.New(), UserId = Guid.NewGuid() });

    private sealed class Resolver(TenantAccess access) : ITenantAccessResolver
    {
        public int Asked { get; private set; }

        public ValueTask<TenantAccess> GetAsync(Guid userId, TenantId tenantId, CancellationToken cancellationToken)
        {
            Asked++;
            return ValueTask.FromResult(access);
        }
    }
}
