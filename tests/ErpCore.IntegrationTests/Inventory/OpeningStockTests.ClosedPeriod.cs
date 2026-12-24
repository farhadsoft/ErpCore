using System.Net;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// Opening stock and "closed until" (GH #786): a document dated in the closed period is neither posted nor cancelled, because the cancel
/// writes its movements and journal entries on the document's date.
/// </summary>
public sealed partial class OpeningStockTests
{
    [Fact]
    public async Task An_opening_dated_in_the_closed_period_is_refused_and_takes_no_number()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var closed = _today.AddDays(-10);
        await CloseBooksAsync(closed);

        foreach (var asOf in new[] { closed.AddDays(-5), closed })
        {
            var refused = await OpenAsync(_company, warehouse, asOf, Line(product, "1", "10.00"));
            await AssertPeriodClosedAsync(refused, closed);
            using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/asOf", out _));
        }

        await AssertNothingPostedAsync(_company);

        // The first day after the closed period is open, and the refusals consumed no number.
        var posted = await PostedAsync(await OpenAsync(_company, warehouse, closed.AddDays(1), Line(product, "1", "10.00")));
        Assert.Equal($"IQ/{_today.Year}/0001", posted.GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_cancel_of_an_opening_dated_in_the_closed_period_is_refused_and_writes_nothing()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var earlier = await ProductAsync(_company, "P-1");
        var onTheDay = await ProductAsync(_company, "P-2");
        var later = await ProductAsync(_company, "P-3");
        var closed = _today.AddDays(-10);
        Guid before = default, last = default, open = default;
        await _company.TrackedAsync(async () =>
        {
            before = await OpenedAsync(warehouse, closed.AddDays(-5), Line(earlier, "1", "10.00"));
            last = await OpenedAsync(warehouse, closed, Line(onTheDay, "2", "10.00"));
            open = await OpenedAsync(warehouse, closed.AddDays(1), Line(later, "3", "10.00"));
        });
        await CloseBooksAsync(closed);
        var stock = await StockSnapshotAsync();
        var journal = await JournalAsync(_company);

        foreach (var document in new[] { before, last })
        {
            await AssertPeriodClosedAsync(await CancelAsync(document), closed);
        }

        Assert.Equal(stock, await StockSnapshotAsync());
        Assert.Equal(journal, await JournalAsync(_company));

        await _company.TrackedAsync(async () => await CancelledAsync(await CancelAsync(open)));

        // Reopened, the refused document is cancelled like any other.
        await CloseBooksAsync(null);
        await _company.TrackedAsync(async () => await CancelledAsync(await CancelAsync(last)));
    }

    private async Task CloseBooksAsync(DateOnly? day)
    {
        var response = await _company.PutJsonAsync(
            "/api/identity/company/closed-until",
            new { closedUntil = day is { } chosen ? Iso(chosen) : null });
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task AssertPeriodClosedAsync(HttpResponseMessage refused, DateOnly closed)
    {
        var body = await refused.Content.ReadAsStringAsync(Ct);
        Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, $"{(int)refused.StatusCode} {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("identity.period_closed", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(Iso(closed), problem.RootElement.GetProperty("closedUntil").GetString());
    }
}
