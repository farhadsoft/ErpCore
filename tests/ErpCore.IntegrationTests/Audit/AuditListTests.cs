using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;
using Npgsql;
using NpgsqlTypes;

namespace ErpCore.IntegrationTests.Audit;

/// <summary>
/// The audit list a reader works with: filters by who, what and when, cursor pages that neither skip nor repeat a row,
/// changes as an array in one shape whatever shape the row was stored in, and the request's trace id on every row an event writes.
/// </summary>
public sealed class AuditListTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Probe = "audit.probe";

    private static readonly Guid Ada = Guid.CreateVersion7();

    private static readonly Guid Bob = Guid.CreateVersion7();

    private static readonly string[] SalesRole = ["Sales"];

    private static readonly string[] AccountantRole = ["Accountant"];

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Each_filter_narrows_the_trail_and_the_range_includes_from_and_excludes_to()
    {
        var tenant = await OpenCompanyAsync("filters");
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var created = await SeedAsync(owner, tenant, "Created", Ada, At(1), Changes(("Note", null, "a")));
        var updated = await SeedAsync(owner, tenant, "Updated", Bob, At(2), Changes(("Note", "a", "b")));
        var deleted = await SeedAsync(owner, tenant, "Deleted", Ada, At(3), Changes(("Note", "b", null)));
        var exported = await SeedAsync(owner, tenant, "export", Bob, At(4), """{"format":"csv","rowCount":3}""");

        Assert.Equal([deleted, created], await IdsAsync($"entityType={Probe}&userId={Ada}"));
        Assert.Equal([updated], await IdsAsync($"entityType={Probe}&action=Updated"));
        Assert.Equal([exported, updated], await IdsAsync($"entityType={Probe}&userId={Bob}"));
        Assert.Equal([deleted, updated], await IdsAsync($"entityType={Probe}&from={Iso(At(2))}&to={Iso(At(4))}"));
        Assert.Equal([exported], await IdsAsync($"from={Iso(At(4))}&to={Iso(At(5))}"));
        Assert.Equal([created], await IdsAsync($"entityType={Probe}&to=2001-01-02"));
    }

    [Theory]
    [InlineData("userId=ada", "audit.filter_invalid")]
    [InlineData("from=yesterday", "audit.filter_invalid")]
    [InlineData("from=2001-03-01&to=2001-02-01", "audit.filter_invalid")]
    [InlineData("from=2001-03-01&to=2001-03-01", "audit.filter_invalid")]
    [InlineData("action=AVeryLongActionName", "audit.filter_invalid")]
    [InlineData("cursor=not-a-cursor", "audit.cursor_invalid")]
    [InlineData("cursor=bm9wZQ", "audit.cursor_invalid")]
    public async Task A_filter_or_cursor_that_does_not_parse_is_a_coded_400(string query, string code)
    {
        await OpenCompanyAsync("bad");

        var response = await _harness.Client.GetAsync($"/api/audit/entries?{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Pages_walk_the_whole_trail_once_even_through_rows_of_the_same_moment()
    {
        var tenant = await OpenCompanyAsync("paging");
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var seeded = new List<(DateTimeOffset At, Guid Id)>();
        for (var i = 0; i < 5; i++)
        {
            // Five rows share one moment: only the id tells them apart, so a page boundary falls inside the tie.
            seeded.Add((At(2), await SeedAsync(owner, tenant, "Updated", Ada, At(2), Changes(("Note", "a", "b")))));
        }

        seeded.Add((At(1), await SeedAsync(owner, tenant, "Created", Ada, At(1), Changes(("Note", null, "a")))));
        seeded.Add((At(3), await SeedAsync(owner, tenant, "Deleted", Ada, At(3), Changes(("Note", "b", null)))));

        var walked = new List<Guid>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await _harness.Client.GetFromJsonAsync<JsonElement>(
                $"/api/audit/entries?entityType={Probe}&take=2{(cursor is null ? string.Empty : $"&cursor={cursor}")}",
                Ct);
            var items = page.GetProperty("items").EnumerateArray().ToList();
            Assert.InRange(items.Count, 1, 2);
            walked.AddRange(items.Select(item => item.GetProperty("id").GetGuid()));
            cursor = page.GetProperty("nextCursor").GetString();
            pages++;
        }
        while (cursor is not null && pages < 10);

        // Newest first, then by id, each row exactly once, and the last page says there is no next one.
        var expected = seeded.OrderByDescending(row => row.At).ThenByDescending(row => row.Id).Select(row => row.Id).ToList();
        Assert.Equal(expected, walked);
        Assert.Equal(4, pages);
    }

    [Fact]
    public async Task Changes_are_an_array_of_field_old_new_whatever_shape_the_row_was_stored_in()
    {
        var tenant = await OpenCompanyAsync("shapes");
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

        // Rows already stored keep their shape (the trail is append-only): the capture's array, an event's object of details, a JSON
        // string holding an array, and a bare scalar.
        await SeedAsync(owner, tenant, "Updated", Ada, At(1), Changes(("Note", "a", "b")));
        await SeedAsync(owner, tenant, "export", Ada, At(2), """{"format":"csv","rowCount":3,"filters":{"from":"2001-01-01"},"empty":null}""");
        await SeedAsync(owner, tenant, "Updated", Ada, At(3), JsonSerializer.Serialize(Changes(("Note", "b", "c"))));
        await SeedAsync(owner, tenant, "noted", Ada, At(4), "42");

        var items = (await _harness.Client.GetFromJsonAsync<JsonElement>($"/api/audit/entries?entityType={Probe}", Ct))
            .GetProperty("items").EnumerateArray().ToList();

        Assert.Equal([("details", null, "42")], Read(items[0]));
        Assert.Equal([("Note", "b", "c")], Read(items[1]));
        // jsonb orders an object's keys its own way, so the details are compared by field.
        Assert.Equal(
            [("empty", null, null), ("filters", null, """{"from":"2001-01-01"}"""), ("format", null, "csv"), ("rowCount", null, "3")],
            Read(items[2]).OrderBy(change => change.Field, StringComparer.Ordinal));
        Assert.Equal([("Note", "a", "b")], Read(items[3]));
    }

    [Fact]
    public async Task An_event_row_carries_the_trace_id_of_the_request_that_wrote_it()
    {
        await OpenCompanyAsync("trace");
        var traceId = ActivityTraceId.CreateRandom().ToHexString();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/reporting/sales/export?from=2026-01-01&to=2026-01-31&format=csv");
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.SendAsync(request, Ct)).StatusCode);

        var entry = Assert.Single(
            (await _harness.Client.GetFromJsonAsync<JsonElement>("/api/audit/entries?entityType=reporting.export&action=export", Ct))
                .GetProperty("items").EnumerateArray());
        Assert.Equal(traceId, entry.GetProperty("correlationId").GetString());
        Assert.Contains(Read(entry), change => change == ("format", null, "csv"));
    }

    [Fact]
    public async Task The_export_holds_the_filtered_range_and_is_itself_recorded()
    {
        var tenant = await OpenCompanyAsync("export");
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var before = await SeedAsync(owner, tenant, "Created", Ada, At(1), Changes(("Note", null, "a")));
        var inside = await SeedAsync(owner, tenant, "Updated", Ada, At(2), Changes(("Note", "a", "b")));
        var other = await SeedAsync(owner, tenant, "Updated", Bob, At(3), Changes(("Note", "b", "c")));
        var traceId = ActivityTraceId.CreateRandom().ToHexString();

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/audit/entries/export?format=csv&userId={Ada}&from=2001-01-15&to=2001-04-01");
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        var response = await _harness.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        var lines = (await response.Content.ReadAsStringAsync(Ct)).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Occurred at,Entity type,Entity id,Action,User id,Changes,Correlation id,Id", lines[0]);
        var row = Assert.Single(lines[1..]);
        Assert.StartsWith($"2001-02-01T00:00:00Z,{Probe},", row, StringComparison.Ordinal);
        Assert.EndsWith(inside.ToString(), row, StringComparison.Ordinal);
        Assert.Contains($",Updated,{Ada},", row, StringComparison.Ordinal);
        Assert.Contains("\"[{\"\"field\"\":\"\"Note\"\",\"\"old\"\":\"\"a\"\"", row, StringComparison.Ordinal);
        Assert.DoesNotContain(before.ToString(), row, StringComparison.Ordinal);
        Assert.DoesNotContain(other.ToString(), row, StringComparison.Ordinal);

        // The download is on the trail itself, with its filters and the request's trace id, and without the exported values.
        var recorded = Assert.Single(
            (await _harness.Client.GetFromJsonAsync<JsonElement>("/api/audit/entries?entityType=audit.entries&action=export", Ct))
                .GetProperty("items").EnumerateArray());
        Assert.Equal(traceId, recorded.GetProperty("correlationId").GetString());
        var details = Read(recorded).ToDictionary(change => change.Field, change => change.New);
        Assert.Equal("csv", details["format"]);
        Assert.Equal("1", details["rowCount"]);
        using var filters = JsonDocument.Parse(details["filters"]!);
        Assert.Equal(Ada, filters.RootElement.GetProperty("userId").GetGuid());
        Assert.Equal("2001-01-15T00:00:00+00:00", filters.RootElement.GetProperty("from").GetString());
        Assert.Equal(JsonValueKind.Null, filters.RootElement.GetProperty("entityType").ValueKind);
    }

    [Fact]
    public async Task The_export_keeps_azerbaijani_letters_and_an_xlsx_cuts_an_oversized_cell_with_a_marker()
    {
        var tenant = await OpenCompanyAsync("export-long");
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var oversized = new string('x', 40_000);
        await SeedAsync(owner, tenant, "Updated", Ada, At(1), Changes(("Note", "Ələsgər", "şəhər"), ("Memo", null, oversized)));

        // CSV: the letters as they are, not \u0259 escapes, and the long value whole.
        var csv = await _harness.Client.GetStringAsync($"/api/audit/entries/export?format=csv&entityType={Probe}", Ct);
        Assert.Contains("Ələsgər", csv, StringComparison.Ordinal);
        Assert.Contains("şəhər", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u0", csv, StringComparison.Ordinal);
        Assert.Contains(oversized, csv, StringComparison.Ordinal);

        // XLSX: a cell holds at most 32767 characters, so the array is cut and says so instead of failing the download.
        var xlsx = await _harness.Client.GetAsync($"/api/audit/entries/export?format=xlsx&entityType={Probe}", Ct);
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        using var stream = new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync(Ct));
        using var workbook = new XLWorkbook(stream);
        var changes = workbook.Worksheet(1).Cell(2, 6).GetString();
        Assert.Equal(32_767, changes.Length);
        Assert.StartsWith("[{\"field\":\"Note\",\"old\":\"Ələsgər\"", changes, StringComparison.Ordinal);
        Assert.EndsWith("characters; the CSV export has them all]", changes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_export_needs_the_audit_permission_and_shows_one_company_only()
    {
        var tenant = await OpenCompanyAsync("export-guard");
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var seeded = await SeedAsync(owner, tenant, "Updated", Ada, At(2), Changes(("Note", "a", "b")));
        var exportPath = $"/api/audit/entries/export?format=csv&entityType={Probe}";

        // Sales has no audit permission; Accountant does.
        var sales = $"audit-export-sales-{Guid.NewGuid():N}@example.com";
        var accountant = $"audit-export-acc-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(sales, SalesRole)).StatusCode);
        await _harness.AcceptInvitationAsync(sales);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(accountant, AccountantRole)).StatusCode);
        await _harness.AcceptInvitationAsync(accountant);

        var seller = _harness.NewBrowser();
        await BffHarness.LoginAsync(seller, sales);
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.GetAsync(exportPath, Ct)).StatusCode);

        var auditor = _harness.NewBrowser();
        await BffHarness.LoginAsync(auditor, accountant);
        var allowed = await auditor.GetAsync(exportPath, Ct);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Contains(seeded.ToString(), await allowed.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Another company exporting the same filter gets the header and none of the first company's rows. Its admin signs in on a
        // browser of its own: the harness's client would resume the first admin's session.
        var otherAdmin = $"audit-list-export-other-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(otherAdmin, "Other");
        await _harness.ConfirmAsync(otherAdmin);
        var outsider = _harness.NewBrowser();
        await BffHarness.LoginAsync(outsider, otherAdmin);
        var foreign = await outsider.GetAsync(exportPath, Ct);
        Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);
        var lines = (await foreign.Content.ReadAsStringAsync(Ct)).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["Occurred at,Entity type,Entity id,Action,User id,Changes,Correlation id,Id"], lines);
    }

    private async Task<Guid> OpenCompanyAsync(string label)
    {
        var admin = $"audit-list-{label}-{Guid.NewGuid():N}@example.com";
        var tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
        return tenant.Value;
    }

    private async Task<List<Guid>> IdsAsync(string query) =>
        [.. (await _harness.Client.GetFromJsonAsync<JsonElement>($"/api/audit/entries?{query}", Ct))
            .GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];

    private static List<(string Field, string? Old, string? New)> Read(JsonElement entry) =>
        [.. entry.GetProperty("changes").EnumerateArray().Select(change => (
            change.GetProperty("field").GetString()!,
            change.GetProperty("old").GetString(),
            change.GetProperty("new").GetString()))];

    private static DateTimeOffset At(int month) => new(2001, month, 1, 0, 0, 0, TimeSpan.Zero);

    private static string Iso(DateTimeOffset moment) => Uri.EscapeDataString(moment.ToString("O", System.Globalization.CultureInfo.InvariantCulture));

    private static string Changes(params (string Field, string? Old, string? New)[] changes) =>
        JsonSerializer.Serialize(changes.Select(change => new { field = change.Field, old = change.Old, @new = change.New }));

    private static async Task<Guid> SeedAsync(NpgsqlConnection owner, Guid tenant, string action, Guid user, DateTimeOffset at, string changes)
    {
        var id = Guid.CreateVersion7();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO audit.entries (id, tenant_id, entity_type, entity_id, action, changes, user_id, occurred_at, correlation_id)
            VALUES (@id, @tenant, @type, @entity, @action, @changes, @user, @at, NULL)
            """,
            owner);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("tenant", tenant);
        command.Parameters.AddWithValue("type", Probe);
        command.Parameters.AddWithValue("entity", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("action", action);
        command.Parameters.Add(new NpgsqlParameter("changes", NpgsqlDbType.Jsonb) { Value = changes });
        command.Parameters.AddWithValue("user", user);
        command.Parameters.AddWithValue("at", at);
        await command.ExecuteNonQueryAsync(Ct);
        return id;
    }
}
