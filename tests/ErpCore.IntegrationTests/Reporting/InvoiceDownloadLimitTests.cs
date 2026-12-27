using System.Net;
using System.Text.Json;
using Npgsql;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// Rule (ERPCO-738): one download holds at most 20 000 invoices and credit notes; above that it is refused with both numbers
/// before a document is read. Its own class: it fills the company with copies, which would change the other figures.
/// </summary>
public sealed class InvoiceDownloadLimitTests(PostgresFixture postgres, GoldenCompany golden)
    : IAsyncLifetime, IClassFixture<GoldenCompany>, IClassFixture<PostgresFixture>
{
    private const int Limit = 20_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => golden.EnsureAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Twenty_thousand_download_and_one_more_is_refused_with_both_numbers()
    {
        const string download = "/api/sales/invoices/export?format=csv";
        var own = await CountAsync();
        await CopyInvoiceAsync(Limit - own);

        var full = await golden.Sales.Client.GetAsync(download, Ct);
        Assert.True(full.StatusCode == HttpStatusCode.OK, $"{(int)full.StatusCode}");
        var lines = (await full.Content.ReadAsStringAsync(Ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(Limit + 1, lines.Length);

        await CopyInvoiceAsync(1);
        var refused = await golden.Sales.Client.GetAsync(download, Ct);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
        var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct)).RootElement;
        Assert.Equal("sales.invoice_export_too_large", problem.GetProperty("code").GetString());
        Assert.Equal(Limit + 1, problem.GetProperty("count").GetInt32());
        Assert.Equal(Limit, problem.GetProperty("limit").GetInt32());

        // A filter that leaves less downloads again.
        var narrowed = await golden.Sales.Client.GetAsync($"{download}&kind=credit_note", Ct);
        Assert.Equal(HttpStatusCode.OK, narrowed.StatusCode);
    }

    private async Task<int> CountAsync()
    {
        await using var connection = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM sales.invoices WHERE tenant_id = (SELECT tenant_id FROM sales.invoices WHERE id = @id)", connection);
        command.Parameters.AddWithValue("id", golden.Data.Invoice);
        return (int)(long)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>Drafts, because the database takes no document that is already posted.</summary>
    private async Task CopyInvoiceAsync(int copies)
    {
        await using var connection = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO sales.invoices
            SELECT copy.*
            FROM sales.invoices AS invoice,
                 generate_series(1, @copies) AS n,
                 jsonb_populate_record(invoice, jsonb_build_object(
                     'id', gen_random_uuid(), 'comment', 'copy ' || n, 'status', 'draft', 'number', NULL, 'posted_at', NULL)) AS copy
            WHERE invoice.id = @id
            """,
            connection);
        command.Parameters.AddWithValue("copies", copies);
        command.Parameters.AddWithValue("id", golden.Data.Invoice);
        Assert.Equal(copies, await command.ExecuteNonQueryAsync(Ct));
    }
}
