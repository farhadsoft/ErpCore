using System.Net;
using ErpCore.IntegrationTests.Metadata;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The journals' search text is refused with 400 when it holds a control character, as the global search refuses it, so a list,
/// and the export taken from it, never answers 500 for what was typed; and when it is longer than 200 characters, as the search
/// of a card refuses it, so that nobody has the server look for thousands of words.
/// </summary>
public sealed class JournalSearchInputTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "journal-search-input");
        await _sales.InitializeAsync();
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.DraftAsync(customer, warehouse, product, 1m, 10m);
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Theory]
    [InlineData("/api/sales/invoices?q=")]
    [InlineData("/api/sales/orders?q=")]
    [InlineData("/api/sales/invoices/export?format=csv&q=")]
    [InlineData("/api/sales/orders/export?format=csv&q=")]
    public async Task A_search_text_with_a_control_character_is_refused(string path)
    {
        var response = await _sales.Client.GetAsync(path + Uri.EscapeDataString("Acme\0"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("sales.query_invalid", await OverlayVersioningTests.CodeAsync(response));
    }

    [Theory]
    [InlineData("/api/sales/invoices?q=")]
    [InlineData("/api/sales/orders?q=")]
    [InlineData("/api/sales/invoices/export?format=csv&q=")]
    [InlineData("/api/sales/orders/export?format=csv&q=")]
    public async Task A_search_text_of_more_than_200_characters_is_refused(string path)
    {
        var response = await _sales.Client.GetAsync(path + new string('a', 201), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("sales.query_invalid", await OverlayVersioningTests.CodeAsync(response));
    }

    [Theory]
    [InlineData("/api/sales/invoices?q=")]
    [InlineData("/api/sales/orders?q=")]
    [InlineData("/api/sales/invoices/export?format=csv&q=")]
    [InlineData("/api/sales/orders/export?format=csv&q=")]
    public async Task A_search_text_of_200_characters_is_searched_for_without_the_spaces_around_it(string path)
    {
        var response = await _sales.Client.GetAsync(path + Uri.EscapeDataString($"  {new string('a', 200)}  "), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ordinary_search_text_still_finds_the_invoice()
    {
        var response = await _sales.Client.GetAsync("/api/sales/invoices?q=acme", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Acme", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }
}
