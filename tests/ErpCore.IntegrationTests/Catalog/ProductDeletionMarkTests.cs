using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// A new product is active whatever the form's empty checkbox sends, and "marked for deletion" is a state of its own that
/// only the mark routes change. It is never read off <c>isActive</c>.
/// </summary>
public sealed class ProductDeletionMarkTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"mark-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task A_new_product_is_active_and_keeps_the_chosen_vat_rate(bool? sent)
    {
        var created = await CreateAsync("N-1", "8", sent);

        Assert.True(created.GetProperty("data").GetProperty("isActive").GetBoolean());
        Assert.Equal("8", created.GetProperty("data").GetProperty("vatRate").GetString());
        Assert.False(created.GetProperty("markedForDeletion").GetBoolean());
    }

    [Fact]
    public async Task Deactivating_a_product_does_not_mark_it()
    {
        var created = await CreateAsync("D-1", "23", true);
        var id = created.GetProperty("id").GetGuid();

        var saved = await _harness.PutJsonAsync(
            $"/api/metadata/records/product/{id}",
            new { version = 1, data = Data("D-1", "23", false) });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var read = await ReadAsync(id);
        Assert.False(read.GetProperty("data").GetProperty("isActive").GetBoolean());
        Assert.False(read.GetProperty("markedForDeletion").GetBoolean());
    }

    [Fact]
    public async Task Marking_keeps_the_product_active_and_shows_in_the_record_and_the_list_until_unmarked()
    {
        var id = (await CreateAsync("M-1", "23", true)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await MarkAsync(id, "mark-for-deletion")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await MarkAsync(id, "mark-for-deletion")).StatusCode);

        var read = await ReadAsync(id);
        Assert.True(read.GetProperty("markedForDeletion").GetBoolean());
        Assert.True(read.GetProperty("data").GetProperty("isActive").GetBoolean());
        // A repeated mark changes nothing: one version for the one change.
        Assert.Equal(2, read.GetProperty("version").GetInt32());

        var list = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/metadata/records/product", Ct);
        Assert.True(Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("markedForDeletion").GetBoolean());

        // A marked product is not accepted on a new document: the other modules read it as not active.
        Assert.False((await AsSeenByDocumentsAsync(id)).IsActive);

        Assert.Equal(HttpStatusCode.NoContent, (await MarkAsync(id, "unmark-for-deletion")).StatusCode);
        Assert.False((await ReadAsync(id)).GetProperty("markedForDeletion").GetBoolean());
        Assert.True((await AsSeenByDocumentsAsync(id)).IsActive);
    }

    [Fact]
    public async Task The_export_leaves_out_marked_products_only_when_asked_to()
    {
        var kept = (await CreateAsync("K-1", "23", true)).GetProperty("id").GetGuid();
        var marked = (await CreateAsync("X-1", "23", true)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await MarkAsync(marked, "mark-for-deletion")).StatusCode);

        var hidden = await ExportAsync("?format=csv&hideMarked=true");
        Assert.Contains(hidden, line => line.StartsWith(kept.ToString(), StringComparison.Ordinal));
        Assert.DoesNotContain(hidden, line => line.StartsWith(marked.ToString(), StringComparison.Ordinal));

        var all = await ExportAsync("?format=csv");
        Assert.Contains(all, line => line.StartsWith(kept.ToString(), StringComparison.Ordinal));
        Assert.Contains(all, line => line.StartsWith(marked.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Marking_an_unknown_product_is_not_found()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await MarkAsync(Guid.CreateVersion7(), "mark-for-deletion")).StatusCode);
    }

    private Task<HttpResponseMessage> MarkAsync(Guid id, string action) =>
        _harness.PostJsonAsync($"/api/catalog/products/{id}/{action}", new { });

    private async Task<string[]> ExportAsync(string query)
    {
        var response = await _harness.Client.GetAsync($"/api/metadata/records/product/export{query}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return text.TrimStart('\uFEFF').Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
    }

    private Task<JsonElement> ReadAsync(Guid id) =>
        _harness.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/product/{id}", Ct);

    private async Task<JsonElement> CreateAsync(string code, string vatRate, bool? isActive)
    {
        var response = await _harness.PostJsonAsync("/api/metadata/records/product", new { data = Data(code, vatRate, isActive) });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<ProductInfo> AsSeenByDocumentsAsync(Guid id)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ErpCore.Infrastructure.Tenancy.TenantContext>().Current = _tenant;
        var product = await scope.ServiceProvider.GetRequiredService<IProductQuery>().GetAsync(id, Ct);
        return Assert.IsType<ProductInfo>(product);
    }

    private static Dictionary<string, object?> Data(string code, string vatRate, bool? isActive)
    {
        var data = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["name"] = "Widget",
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = vatRate,
        };
        if (isActive is { } active)
        {
            data["isActive"] = active;
        }

        return data;
    }
}
