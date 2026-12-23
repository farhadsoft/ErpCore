using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Numbering;

/// <summary>A code format and its audit entry are one write (GH #771): when the audit trail cannot be written, the format stays as it was.</summary>
public sealed class CodeFormatAuditTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private readonly TenantId _tenant = TenantId.New();

    private readonly FailingSink _sink = new();

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, configureServices: services =>
        {
            services.AddSingleton(_sink);
            services.AddScoped<IAuditSink>(provider => provider.GetRequiredService<FailingSink>());
        });
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task FailingAuditWriteLeavesRuleUnchanged()
    {
        // The first format of the company.
        _sink.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => SetAsync("OLD-", expectedVersion: 0));
        Assert.Empty(await StoredAsync());

        _sink.Fail = false;
        Assert.True((await SetAsync("OLD-", expectedVersion: 0)).IsSuccess);

        // A change of an existing one.
        _sink.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => SetAsync("NEW-", expectedVersion: 1));
        Assert.Equal(["OLD-|5|0|1|true|1"], await StoredAsync());
    }

    private async Task<Result<SeriesFormat>> SetAsync(string prefix, int expectedVersion)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _tenant;
        return await scope.ServiceProvider.GetRequiredService<ICodeSeriesService>().SetFormatAsync(
            "PRODUCT",
            new SeriesFormat(prefix, 5, YearPart: false, StartValue: 1, Enabled: true, Version: 0),
            expectedVersion,
            Ct);
    }

    private async Task<IReadOnlyList<string>> StoredAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"""
            SELECT concat_ws('|', prefix, digits, year_part, start_value, enabled::text, version)
            FROM numbering.series_formats WHERE tenant_id = '{_tenant.Value}'
            """,
            Ct);
    }

    private sealed class FailingSink : IAuditSink
    {
        public bool Fail { get; set; }

        public Task WriteAsync(IReadOnlyList<AuditRecord> records, DbContext source, CancellationToken cancellationToken) =>
            Fail ? throw new InvalidOperationException("the audit trail is unavailable") : Task.CompletedTask;
    }
}
