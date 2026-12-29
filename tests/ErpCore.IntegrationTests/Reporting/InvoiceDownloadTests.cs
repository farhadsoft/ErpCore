using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.Infrastructure.Export;
using Npgsql;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// Rule (ERPCO-741): the invoice download is written row by row, so it holds every document the filters match, newest first and each
/// once, up to the cap of every export. Its own class: it fills the company with copies, which would change the other figures.
/// </summary>
public sealed class InvoiceDownloadTests(PostgresFixture postgres, GoldenCompany golden)
    : IAsyncLifetime, IClassFixture<GoldenCompany>, IClassFixture<PostgresFixture>
{
    private const string Download = "/api/sales/invoices/export";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => golden.EnsureAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_long_list_downloads_whole_in_both_formats_and_the_cap_still_refuses()
    {
        // Past the 20 000 that the file built in memory could hold (ERPCO-738), and not a multiple of the pages it is read in.
        const int documents = 20_001;
        await CopyInvoiceAsync(documents - await CountAsync());

        var csv = await golden.Sales.Client.GetAsync($"{Download}?format=csv", Ct);
        Assert.True(csv.StatusCode == HttpStatusCode.OK, $"{(int)csv.StatusCode}");
        Assert.Equal("sales-invoices.csv", csv.Content.Headers.ContentDisposition!.FileName);
        var ids = (await csv.Content.ReadAsStringAsync(Ct))
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(line => line[..36])
            .ToArray();
        Assert.Equal(documents, ids.Length);
        Assert.Equal(ids.Distinct().OrderDescending(StringComparer.Ordinal), ids);

        var xlsx = await golden.Sales.Client.GetAsync($"{Download}?format=xlsx", Ct);
        Assert.True(xlsx.StatusCode == HttpStatusCode.OK, $"{(int)xlsx.StatusCode}");
        using (var stream = new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync(Ct)))
        using (var workbook = new XLWorkbook(stream))
        {
            var sheet = workbook.Worksheet("Report");
            Assert.Equal(ids, sheet.RowsUsed().Skip(1).Select(row => row.Cell(1).GetString()));
        }

        // The cap of every export stands, and is told before a document is read.
        await CopyInvoiceAsync(ExportLimits.Rows - documents);
        var refused = await golden.Sales.Client.GetAsync($"{Download}?format=csv", Ct);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
        var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct)).RootElement;
        Assert.Equal("reporting.export_too_large", problem.GetProperty("code").GetString());

        // A filter that leaves less downloads again.
        var narrowed = await golden.Sales.Client.GetAsync($"{Download}?format=csv&kind=credit_note", Ct);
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
        // The database computes some columns itself and takes no value for them, so the copy names the others.
        var columns = await TestDatabase.StringsAsync(
            connection,
            "SELECT quote_ident(column_name) FROM information_schema.columns WHERE table_schema = 'sales' "
            + "AND table_name = 'invoices' AND is_generated = 'NEVER' ORDER BY ordinal_position",
            Ct);
        Assert.Equal(copies, await TestDatabase.ExecuteAsync(
            connection,
            $"""
            INSERT INTO sales.invoices ({string.Join(", ", columns)})
            SELECT {string.Join(", ", columns.Select(column => "copy." + column))}
            FROM sales.invoices AS invoice,
                 generate_series(1, {copies}) AS n,
                 jsonb_populate_record(invoice, jsonb_build_object(
                     'id', gen_random_uuid(), 'comment', 'copy ' || n, 'status', 'draft', 'number', NULL, 'posted_at', NULL)) AS copy
            WHERE invoice.id = '{golden.Data.Invoice}'
            """,
            Ct));
    }
}
