using System.Net;
using System.Text;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Catalog.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>An opening stock file holds costs and codes, and an exception's message can quote them: the log keeps its type only.</summary>
public sealed class OpeningStockFileLogTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Secret = "GIZLI-7431";

    [Fact]
    public async Task A_load_that_breaks_and_a_refused_row_leave_no_value_in_the_log()
    {
        var logs = new CapturingLoggerProvider();
        var broken = new Switch();
        await using var host = new BffHarness(postgres, configureServices: services =>
        {
            services.AddSingleton<ILoggerProvider>(logs);
            services.AddLogging(logging => logging.AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace));
            var original = services.Single(service => service.ServiceType == typeof(IProductQuery));
            services.Remove(original);
            services.AddScoped<IProductQuery>(provider =>
                new BreakingProducts((IProductQuery)ActivatorUtilities.CreateInstance(provider, original.ImplementationType!), broken));
        });
        await host.InitializeAsync();
        await using var company = SalesHarness.OnHost(host, "opening-log", "AZ", "AZN", taxId: null);
        await company.InitializeAsync();
        await company.CreateWarehouseAsync();
        logs.Lines.Clear();

        var refused = await LoadAsync(company, $"MAIN,{Secret},1,1\nMAIN,X,{Secret},1\n");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

        broken.IsOn = true;
        var stopped = await LoadAsync(company, $"MAIN,{Secret},1,1\n");

        Assert.Equal(HttpStatusCode.InternalServerError, stopped.StatusCode);
        var body = await stopped.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("metadata.import_stopped", body, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, body, StringComparison.Ordinal);
        Assert.DoesNotContain(logs.Lines, line => line.Text.Contains(Secret, StringComparison.Ordinal));
        var line = Assert.Single(logs.Lines, line => line.Category.EndsWith("OpeningStockImportService", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Contains(nameof(InvalidOperationException), line.Message, StringComparison.Ordinal);
    }

    private static async Task<HttpResponseMessage> LoadAsync(SalesHarness company, string rows)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/opening-stock/import/apply?asOf={company.TodayPlus(0)}")
        {
            Content = new StringContent("warehouse,code,quantity,unitCost\n" + rows, Encoding.UTF8, "text/csv"),
        };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(company.Client));
        return await company.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private sealed class Switch
    {
        public bool IsOn { get; set; }
    }

    private sealed class BreakingProducts(IProductQuery inner, Switch broken) : IProductQuery
    {
        public Task<IReadOnlyDictionary<string, ProductInfo>> GetByCodesAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken) =>
            broken.IsOn
                ? throw new InvalidOperationException($"cannot read ({string.Join(", ", codes)})")
                : inner.GetByCodesAsync(codes, cancellationToken);

        public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) => inner.ExistsAsync(id, cancellationToken);

        public Task<ProductInfo?> GetAsync(Guid id, CancellationToken cancellationToken) => inner.GetAsync(id, cancellationToken);

        public Task<IReadOnlyDictionary<Guid, ProductInfo>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            inner.GetManyAsync(ids, cancellationToken);

        public Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            inner.GetNamesAsync(ids, cancellationToken);

        public Task<IReadOnlyDictionary<Guid, string>> GetKindsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            inner.GetKindsAsync(ids, cancellationToken);

        public Task<IReadOnlyDictionary<Guid, string>> GetUnitCodesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            inner.GetUnitCodesAsync(ids, cancellationToken);

        public Task<IReadOnlyDictionary<Guid, ProductLabel>> GetLabelsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            inner.GetLabelsAsync(ids, cancellationToken);

        public Task<Guid?> FindByBarcodeAsync(string code, CancellationToken cancellationToken) =>
            inner.FindByBarcodeAsync(code, cancellationToken);

        public Task<IReadOnlyList<ProductSearchHit>> SearchAsync(string text, int limit, CancellationToken cancellationToken) =>
            inner.SearchAsync(text, limit, cancellationToken);

        public Task<GoodsPage> GoodsAsync(int skip, int take, CancellationToken cancellationToken) =>
            inner.GoodsAsync(skip, take, cancellationToken);
    }
}
