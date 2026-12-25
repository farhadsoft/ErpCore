using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Identity.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// The access resolver answers about anyone, and the identity of the request that asks stays what it was: the audit log names the user
/// the request carries, so a question about another member must not leave that member behind.
/// </summary>
public sealed class TenantAccessResolverTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private readonly Guid _caller = Guid.NewGuid();

    private readonly TenantId _callersCompany = new(Guid.NewGuid());

    private BffHarness _harness = null!;

    private TenantId _tenant;

    private Guid _member;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        _tenant = await _harness.SignUpAsync($"access-{Guid.NewGuid():N}@example.com", "Acme");
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        _member = Guid.Parse(Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT user_id::text FROM identity.tenant_memberships WHERE tenant_id = '{_tenant.Value}'",
            Ct)));
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Reading_another_members_access_leaves_the_identity_of_the_request()
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var request = Request(scope);
        var access = scope.ServiceProvider.GetRequiredService<ITenantAccessResolver>();

        // Nothing cached, so the role tables are read as the member; the answer shows that they were.
        await ForgetAsync();
        Assert.True((await access.GetAsync(_member, _tenant, Ct)).Has("any.permission"));
        AssertCaller(request);

        // Expired by the clock: the second way to the same read.
        _harness.Clock.Advance(AccessCache.Lifetime + TimeSpan.FromSeconds(1));
        Assert.True((await access.GetAsync(_member, _tenant, Ct)).Has("any.permission"));
        AssertCaller(request);
    }

    [Fact]
    public async Task A_request_without_an_identity_still_has_none_after_the_call()
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        await ForgetAsync();

        Assert.True((await scope.ServiceProvider.GetRequiredService<ITenantAccessResolver>().GetAsync(_member, _tenant, Ct)).IsActive);

        var request = scope.ServiceProvider.GetRequiredService<TenantContext>();
        Assert.Null(request.UserId);
        Assert.Null(request.Current);
    }

    [Fact]
    public async Task A_read_that_fails_leaves_the_identity_of_the_request()
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var request = Request(scope);
        await ForgetAsync();

        // The clock is asked last, inside the load, when the member is already published.
        var clock = new FailingClock(request);
        var access = new CachedTenantAccessResolver(
            scope.ServiceProvider.GetRequiredService<IdentityDbContext>(),
            _harness.Factory.Services.GetRequiredService<HybridCache>(),
            request,
            clock);

        await Assert.ThrowsAsync<TimeoutException>(async () => await access.GetAsync(_member, _tenant, Ct));
        Assert.Equal(_member, clock.PublishedUser);
        AssertCaller(request);
    }

    private TenantContext Request(AsyncServiceScope scope)
    {
        var request = scope.ServiceProvider.GetRequiredService<TenantContext>();
        request.UserId = _caller;
        request.Current = _callersCompany;
        return request;
    }

    private void AssertCaller(TenantContext request)
    {
        Assert.Equal(_caller, request.UserId);
        Assert.Equal(_callersCompany, request.Current);
    }

    private ValueTask ForgetAsync() =>
        AccessCache.InvalidateAsync(_harness.Factory.Services.GetRequiredService<HybridCache>(), _member, _tenant, Ct);

    /// <summary>Fails the load after its queries, and keeps the user that was published at that moment.</summary>
    private sealed class FailingClock(TenantContext request) : IClock
    {
        public Guid? PublishedUser { get; private set; }

        public DateTimeOffset UtcNow
        {
            get
            {
                PublishedUser = request.UserId;
                throw new TimeoutException("The read failed.");
            }
        }
    }
}
