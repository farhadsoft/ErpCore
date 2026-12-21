using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// One real host for a whole test class: building the host and starting it costs more than a Fact's assertions, so a class
/// that shares no state through its company boots it once and opens a company per Fact on top of it.
///
/// A Fact that asserts company-wide totals, or changes company settings, must open its own company: a shared company would make those
/// assertions depend on the order the Facts ran in. The class says which of the two it does.
/// </summary>
public sealed class SharedHost : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    private BffHarness? _harness;

    /// <summary>The one host of the class; call <see cref="EnsureStartedAsync"/> first.</summary>
    internal BffHarness Harness => _harness ?? throw new InvalidOperationException("The shared host has not been started.");

    /// <summary>Starts the host on first use; a second caller gets the one already running.</summary>
    internal async ValueTask<BffHarness> EnsureStartedAsync(PostgresFixture postgres)
    {
        await _gate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            if (_harness is not null)
            {
                return _harness;
            }

            var harness = new BffHarness(postgres);
            await harness.InitializeAsync();
            _harness = harness;
            return harness;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// A fresh company on the shared host: sign-up, confirmation, and a login in a browser of its own, so the company's session never
    /// depends on another Fact's.
    /// </summary>
    public async Task<Company> OpenCompanyAsync(string prefix)
    {
        var host = Harness;
        var admin = $"{prefix}-{Guid.NewGuid():N}@example.com";
        var tenant = await host.SignUpAsync(admin, "Acme");
        await host.ConfirmAsync(admin);
        var browser = host.NewBrowser();
        await BffHarness.LoginAsync(browser, admin);
        return new Company(tenant, browser, admin);
    }

    /// <summary>One company of the shared host: its tenant, the browser signed in to it, and the admin that owns it.</summary>
    public sealed record Company(TenantId Tenant, HttpClient Browser, string Admin);

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
