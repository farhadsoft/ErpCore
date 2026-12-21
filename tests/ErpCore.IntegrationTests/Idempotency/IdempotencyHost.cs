using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Idempotency;

/// <summary>
/// One host for an idempotency test class, with <see cref="IdempotencyProbe"/> on every context. Every Fact opens its own company,
/// because the assertions count the company's payments, documents and movements.
/// </summary>
public class IdempotencyHost : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    private BffHarness? _harness;

    internal BffHarness Harness => _harness ?? throw new InvalidOperationException("The host has not been started.");

    internal IdempotencyProbe Probe => Harness.Factory.Services.GetRequiredService<IdempotencyProbe>();

    /// <summary>A fresh company on the host, signed in in a browser of its own.</summary>
    internal async Task<SalesHarness> OpenCompanyAsync(PostgresFixture postgres)
    {
        await _gate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            if (_harness is null)
            {
                var harness = new BffHarness(postgres, configureServices: Configure);
                await harness.InitializeAsync();
                _harness = harness;
            }
        }
        finally
        {
            _gate.Release();
        }

        var company = SalesHarness.OnHost(Harness, "idempotency");
        await company.InitializeAsync();
        return company;
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }

        _gate.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The host's services; a derived host adds its own seams after the probe.</summary>
    protected virtual void Configure(IServiceCollection services) => IdempotencyProbe.AddTo(services);
}
