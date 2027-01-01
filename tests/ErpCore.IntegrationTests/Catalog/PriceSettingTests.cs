using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The price-setting document, draft side, and the past-date switch (GH #775, PR B1): a draft is created, read, changed with its version
/// and deleted; a user without the cost permission never sees or disturbs the cost list; the single-price route needs
/// <c>catalog.prices.post</c> and refuses a start date before today unless the company allows it; and the database itself refuses every
/// change to a posted or unposted document.
/// </summary>
public sealed class PriceSettingTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string Documents = "/api/catalog/price-setting/documents";

    private SharedHost.Company _company = null!;

    private Guid _retail;

    private Guid _cost;

    private Guid _product;

    private HttpClient Admin => _company.Browser;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await host.OpenCompanyAsync("price-setting");
        var lists = (await ReadAsync(Admin, "/api/catalog/price-lists")).EnumerateArray().ToList();
        _retail = lists.Single(list => list.GetProperty("name").GetString() == "Sales").GetProperty("id").GetGuid();
        _cost = lists.Single(list => list.GetProperty("name").GetString() == "Cost").GetProperty("id").GetGuid();
        _product = await CreateProductAsync();
    }

    public ValueTask DisposeAsync()
    {
        Admin.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_draft_is_created_read_changed_with_its_version_and_deleted()
    {
        var created = await CreateAsync(Body(version: null, lists: [_retail], price: "12.3456"));
        Assert.Equal("draft", created.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("number").ValueKind);
        var id = created.GetProperty("id").GetGuid();
        var version = created.GetProperty("version").GetInt32();
        var cell = created.GetProperty("lines")[0].GetProperty("cells")[0];
        Assert.Equal("12.3456", cell.GetProperty("newUnitPrice").GetString());

        var stale = await BffHarness.PutJsonAsync(Admin, $"{Documents}/{id}", Body(version + 7, [_retail], "1"));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("catalog.write_contended", Code(await stale.Content.ReadAsStringAsync(Ct)));

        var changed = await BffHarness.PutJsonAsync(Admin, $"{Documents}/{id}", Body(version, [_retail], "13"));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var read = await ReadAsync(Admin, $"{Documents}/{id}");
        Assert.Equal("13", read.GetProperty("lines")[0].GetProperty("cells")[0].GetProperty("newUnitPrice").GetString());
        Assert.Equal(version + 1, read.GetProperty("version").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(Admin, $"{Documents}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.GetAsync($"{Documents}/{id}", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("1.23456")]
    [InlineData("-1")]
    [InlineData("1e3")]
    [InlineData("100000000000000")]
    public async Task A_new_price_outside_four_decimals_and_the_range_is_refused_with_its_row_path(string price)
    {
        var response = await BffHarness.PostJsonAsync(Admin, Documents, Body(null, [_retail], price));

        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.UnprocessableEntity, $"{price}: {(int)response.StatusCode} {body}");
        Assert.Equal("catalog.price_setting.invalid", Code(body));
        Assert.Contains("/lines/0/cells/0/newUnitPrice", body, StringComparison.Ordinal);
        Assert.Equal(0, (await ReadAsync(Admin, Documents)).GetArrayLength());
    }

    [Fact]
    public async Task A_member_without_cost_access_neither_sees_nor_disturbs_the_cost_list_of_a_draft()
    {
        var created = await CreateAsync(Body(null, [_retail, _cost], "5"));
        var id = created.GetProperty("id").GetGuid();
        using var member = await MemberWithAsync(["catalog.read", "catalog.write"]);

        var seen = await ReadAsync(member, $"{Documents}/{id}");
        Assert.Equal([_retail], seen.GetProperty("lists").EnumerateArray().Select(list => list.GetProperty("priceListId").GetGuid()));
        Assert.DoesNotContain(_cost.ToString(), seen.GetRawText(), StringComparison.Ordinal);

        var asked = await BffHarness.PostJsonAsync(member, Documents, Body(null, [_cost], "1"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, asked.StatusCode);

        var saved = await BffHarness.PutJsonAsync(member, $"{Documents}/{id}", Body(seen.GetProperty("version").GetInt32(), [_retail], "6"));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var full = await ReadAsync(Admin, $"{Documents}/{id}");
        var prices = full.GetProperty("lines")[0].GetProperty("cells").EnumerateArray()
            .ToDictionary(cell => cell.GetProperty("priceListId").GetGuid(), cell => cell.GetProperty("newUnitPrice").GetString());
        Assert.Equal("6", prices[_retail]);
        Assert.Equal("5", prices[_cost]);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM catalog.price_setting_cells WHERE price_list_id = '{_cost}' AND new_unit_price = 5",
                Ct));
    }

    [Fact]
    public async Task The_past_date_switch_is_off_by_default_and_only_a_settings_manager_changes_it()
    {
        Assert.False((await ReadAsync(Admin, "/api/catalog/price-settings")).GetProperty("allowPastDates").GetBoolean());
        using var writer = await MemberWithAsync(["catalog.read", "catalog.write", "catalog.prices.post"]);

        Assert.Equal(HttpStatusCode.Forbidden, (await BffHarness.PutJsonAsync(writer, "/api/catalog/price-settings", new { allowPastDates = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(Admin, "/api/catalog/price-settings", new { allowPastDates = true })).StatusCode);
        Assert.True((await ReadAsync(writer, "/api/catalog/price-settings")).GetProperty("allowPastDates").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(Admin, "/api/catalog/price-settings", new { allowPastDates = false })).StatusCode);
    }

    [Fact]
    public async Task A_single_price_needs_catalog_prices_post_and_a_start_date_that_is_not_before_today()
    {
        var path = $"/api/catalog/price-lists/{_retail}/items";
        using var writer = await MemberWithAsync(["catalog.read", "catalog.write"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await BffHarness.PutJsonAsync(writer, path, new { productId = _product, unitPrice = "1" })).StatusCode);

        var today = CompanyTime.Today(host.Harness.Clock.UtcNow, CompanyTime.DefaultZone("PL"));
        var yesterday = await BffHarness.PutJsonAsync(Admin, path, new { productId = _product, unitPrice = "1", validFrom = $"{today.AddDays(-1):yyyy-MM-dd}" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, yesterday.StatusCode);
        var body = await yesterday.Content.ReadAsStringAsync(Ct);
        Assert.Equal("catalog.price_date_past", Code(body));
        Assert.Contains("/validFrom", body, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(Admin, path, new { productId = _product, unitPrice = "1" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await BffHarness.PutJsonAsync(Admin, path, new { productId = _product, unitPrice = "2", validFrom = $"{today.AddDays(30):yyyy-MM-dd}" })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(Admin, "/api/catalog/price-settings", new { allowPastDates = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(Admin, path, new { productId = _product, unitPrice = "1", validFrom = "2020-01-01" })).StatusCode);

        var tooBig = await BffHarness.PutJsonAsync(Admin, path, new { productId = _product, unitPrice = "100000000000000" });
        Assert.Equal(HttpStatusCode.BadRequest, tooBig.StatusCode);
        Assert.Equal("catalog.price_invalid", Code(await tooBig.Content.ReadAsStringAsync(Ct)));
    }

    [Fact]
    public async Task A_comment_over_1000_characters_and_an_empty_row_are_refused_with_422_not_500()
    {
        var long_ = await BffHarness.PostJsonAsync(Admin, Documents, new { comment = new string('x', 1001), priceListIds = new[] { _retail }, lines = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, long_.StatusCode);
        Assert.Contains("/comment", await long_.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var nul = await BffHarness.PostJsonAsync(Admin, Documents, new { comment = "a\0b", priceListIds = new[] { _retail }, lines = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, nul.StatusCode);
        Assert.Contains("/comment", await nul.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var empty = await BffHarness.PostJsonAsync(Admin, Documents, new { priceListIds = new[] { _retail }, lines = new object?[] { null } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, empty.StatusCode);
        var emptyCell = await BffHarness.PostJsonAsync(Admin, Documents, new { priceListIds = new[] { _retail }, lines = new[] { new { productId = _product, cells = new object?[] { null } } } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, emptyCell.StatusCode);
    }

    [Fact]
    public async Task The_audit_trail_of_a_draft_price_hides_its_value_from_a_member_without_cost_access()
    {
        await CreateAsync(Body(null, [_retail], "7.7777"));
        using var member = await MemberWithAsync(["catalog.read", "audit.entries.read"]);

        var seen = await member.GetStringAsync("/api/audit/entries?entityType=PriceSettingCell", Ct);
        var admin = await Admin.GetStringAsync("/api/audit/entries?entityType=PriceSettingCell", Ct);

        Assert.Contains("7.7777", admin, StringComparison.Ordinal);
        Assert.DoesNotContain("7.7777", seen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_single_price_waits_for_the_company_price_lock_and_then_sees_the_row_a_document_wrote()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, held);
        await using (var take = new NpgsqlCommand($"SELECT pg_advisory_xact_lock(hashtext('catalog.prices:' || '{_company.Tenant.Value}'))", owner, held))
        {
            await take.ExecuteNonQueryAsync(Ct);
        }

        // A row of a document appears while the writer waits: only a read made after the lock sees it, and refuses.
        var path = $"/api/catalog/price-lists/{_retail}/items";
        var draft = (await CreateAsync(Body(null, [_retail], "1"))).GetProperty("id").GetGuid();
        // One explicit date for the request and the inserted row, so the test does not depend on the hour of the day.
        var validFrom = CompanyTime.Today(host.Harness.Clock.UtcNow, CompanyTime.DefaultZone("PL")).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var write = BffHarness.PutJsonAsync(Admin, path, new { productId = _product, unitPrice = "3.5000", validFrom });
        await WaitForWaiterAsync(holderPid, write);
        await using (var source = new NpgsqlCommand(
            $"INSERT INTO catalog.price_list_items (id, tenant_id, price_list_id, product_id, unit_price, valid_from, source_document_id) VALUES (gen_random_uuid(), '{_company.Tenant.Value}', '{_retail}', '{_product}', 1, '{validFrom}'::date, '{draft}')",
            owner,
            held))
        {
            await source.ExecuteNonQueryAsync(Ct);
        }

        await held.CommitAsync(Ct);

        var answered = await write;
        Assert.Equal(HttpStatusCode.Conflict, answered.StatusCode);
        Assert.Equal("catalog.price_setting.already_set", Code(await answered.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM catalog.price_list_items WHERE price_list_id = '{_retail}' AND product_id = '{_product}' AND unit_price = 1 AND source_document_id = '{draft}'",
                Ct));
    }

    [Fact]
    public async Task A_draft_change_waits_for_the_row_lock_of_its_header_and_then_finds_it_posted()
    {
        var created = await CreateAsync(Body(null, [_retail], "1"));
        var id = created.GetProperty("id").GetGuid();
        var version = created.GetProperty("version").GetInt32();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, held);
        await using (var post = new NpgsqlCommand(
            $"UPDATE catalog.price_setting_documents SET status = 'posted', number = 'T-{Guid.NewGuid().ToString("N")[..12]}', posted_at = now(), version = version + 1 WHERE id = '{id}'",
            owner,
            held))
        {
            await post.ExecuteNonQueryAsync(Ct);
        }

        var write = BffHarness.PutJsonAsync(Admin, $"{Documents}/{id}", Body(version, [_retail], "2"));
        await WaitForWaiterAsync(holderPid, write);
        await held.CommitAsync(Ct);

        var answered = await write;
        Assert.Equal(HttpStatusCode.Conflict, answered.StatusCode);
        Assert.Equal("catalog.price_setting.not_draft", Code(await answered.Content.ReadAsStringAsync(Ct)));
    }

    private static async Task<int> HolderPidAsync(NpgsqlConnection holder, NpgsqlTransaction transaction)
    {
        await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", holder, transaction);
        return (int)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>
    /// Waits until a backend of this database is blocked by the holder's transaction, on a connection of its own (a transaction keeps the
    /// activity it first saw), and fails at once if the request answered without waiting.
    /// </summary>
    private async Task WaitForWaiterAsync(int holderPid, Task request)
    {
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct =>
            {
                if (request.IsCompleted)
                {
                    throw new InvalidOperationException("The request finished without waiting for the lock.");
                }

                await using var command = new NpgsqlCommand(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND @holder = ANY(pg_blocking_pids(pid))",
                    watcher);
                command.Parameters.AddWithValue("holder", holderPid);
                return (long)(await command.ExecuteScalarAsync(ct))!;
            },
            waiting => waiting >= 1,
            "one request waiting on the lock",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)),
            describe: waiting => $"waiting backends={waiting}");
    }

    [Fact]
    public async Task The_database_refuses_every_change_to_a_posted_or_unposted_document_and_its_rows()
    {
        var created = await CreateAsync(Body(null, [_retail], "9"));
        var draft = created.GetProperty("id").GetGuid();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var tenant = _company.Tenant.Value;

        // Born posted, and posted without a number, are refused; a draft is posted only with its number and time.
        await RefusedAsync(owner, $"INSERT INTO catalog.price_setting_documents (id, tenant_id, status, number, document_date, comment, zero_prices_off, created_at, posted_at, updated_at, version) VALUES (gen_random_uuid(), '{tenant}', 'posted', 'X1', current_date, '', true, now(), now(), now(), 1)");
        await RefusedAsync(owner, $"UPDATE catalog.price_setting_documents SET status = 'posted', posted_at = now() WHERE id = '{draft}'");
        await RefusedAsync(owner, $"UPDATE catalog.price_setting_documents SET status = 'unposted' WHERE id = '{draft}'");
        await TestDatabase.ExecuteAsync(owner, $"UPDATE catalog.price_setting_documents SET status = 'posted', number = 'T-1', posted_at = now() WHERE id = '{draft}'", Ct);

        string[] refused =
        [
            $"UPDATE catalog.price_setting_documents SET comment = 'x' WHERE id = '{draft}'",
            $"DELETE FROM catalog.price_setting_documents WHERE id = '{draft}'",
            $"UPDATE catalog.price_setting_cells SET new_unit_price = 1 WHERE line_id IN (SELECT id FROM catalog.price_setting_lines WHERE document_id = '{draft}')",
            $"DELETE FROM catalog.price_setting_cells WHERE line_id IN (SELECT id FROM catalog.price_setting_lines WHERE document_id = '{draft}')",
            $"UPDATE catalog.price_setting_lines SET row_no = 9 WHERE document_id = '{draft}'",
            $"DELETE FROM catalog.price_setting_lines WHERE document_id = '{draft}'",
            $"UPDATE catalog.price_setting_lists SET position = 2 WHERE document_id = '{draft}'",
            $"DELETE FROM catalog.price_setting_lists WHERE document_id = '{draft}'",
            $"INSERT INTO catalog.price_setting_lists (id, tenant_id, document_id, price_list_id, position) VALUES (gen_random_uuid(), '{tenant}', '{draft}', '{_cost}', 2)",
        ];
        foreach (var sql in refused)
        {
            await RefusedAsync(owner, sql);
        }

        // The one change a post allows: undo it once, naming who and when, and nothing else moving.
        await RefusedAsync(owner, $"UPDATE catalog.price_setting_documents SET status = 'unposted' WHERE id = '{draft}'");
        await RefusedAsync(owner, $"UPDATE catalog.price_setting_documents SET status = 'unposted', unposted_at = now(), unposted_by = gen_random_uuid(), comment = 'x' WHERE id = '{draft}'");
        await TestDatabase.ExecuteAsync(owner, $"UPDATE catalog.price_setting_documents SET status = 'unposted', unposted_at = now(), unposted_by = gen_random_uuid(), version = version + 1 WHERE id = '{draft}'", Ct);
        await RefusedAsync(owner, $"UPDATE catalog.price_setting_documents SET status = 'posted' WHERE id = '{draft}'");
        await RefusedAsync(owner, $"UPDATE catalog.price_setting_documents SET version = version + 1 WHERE id = '{draft}'");
        await RefusedAsync(owner, $"DELETE FROM catalog.price_setting_documents WHERE id = '{draft}'");

        // Through the API: a document that was posted is neither changed nor deleted.
        var put = await BffHarness.PutJsonAsync(Admin, $"{Documents}/{draft}", Body(1, [_retail], "1"));
        Assert.Equal(HttpStatusCode.Conflict, put.StatusCode);
        Assert.Equal("catalog.price_setting.not_draft", Code(await put.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(HttpStatusCode.Conflict, (await DeleteAsync(Admin, $"{Documents}/{draft}")).StatusCode);
    }

    [Fact]
    public async Task A_draft_delete_waits_for_the_row_lock_of_its_header_and_then_finds_it_posted()
    {
        var created = await CreateAsync(Body(null, [_retail], "1"));
        var id = created.GetProperty("id").GetGuid();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, held);
        await using (var post = new NpgsqlCommand(
            $"UPDATE catalog.price_setting_documents SET status = 'posted', number = 'T-{Guid.NewGuid().ToString("N")[..12]}', posted_at = now(), version = version + 1 WHERE id = '{id}'",
            owner,
            held))
        {
            await post.ExecuteNonQueryAsync(Ct);
        }

        var delete = DeleteAsync(Admin, $"{Documents}/{id}");
        await WaitForWaiterAsync(holderPid, delete);
        await held.CommitAsync(Ct);

        var answered = await delete;
        Assert.Equal(HttpStatusCode.Conflict, answered.StatusCode);
        Assert.Equal("catalog.price_setting.not_draft", Code(await answered.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_setting_documents WHERE id = '{id}'", Ct));
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM catalog.price_setting_cells WHERE line_id IN (SELECT id FROM catalog.price_setting_lines WHERE document_id = '{id}')",
                Ct));
    }

    [Fact]
    public async Task A_single_price_does_not_replace_a_row_that_a_document_wrote()
    {
        var path = $"/api/catalog/price-lists/{_retail}/items";
        var draft = (await CreateAsync(Body(null, [_retail], "1"))).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(Admin, path, new { productId = _product, unitPrice = "1" })).StatusCode);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE catalog.price_list_items SET source_document_id = '{draft}' WHERE price_list_id = '{_retail}' AND product_id = '{_product}'",
            Ct);
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_list_items WHERE source_document_id = '{draft}'", Ct));

        Assert.Equal(HttpStatusCode.Conflict, (await BffHarness.PutJsonAsync(Admin, path, new { productId = _product, unitPrice = "2" })).StatusCode);

        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_list_items WHERE source_document_id = '{draft}' AND unit_price = 1", Ct));
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.product_card_prices WHERE product_id = '{_product}'", Ct));
    }

    [Fact]
    public async Task A_cell_never_names_the_price_list_of_another_company_the_composite_key_refuses_it()
    {
        var draft = (await CreateAsync(Body(null, [_retail], "1"))).GetProperty("id").GetGuid();
        var other = await host.OpenCompanyAsync("price-setting-other");
        var foreign = (await ReadAsync(other.Browser, "/api/catalog/price-lists")).EnumerateArray()
            .First(list => list.GetProperty("name").GetString() == "Sales").GetProperty("id").GetGuid();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO catalog.price_setting_cells (id, tenant_id, line_id, price_list_id, new_unit_price, had_previous_row) SELECT gen_random_uuid(), '{_company.Tenant.Value}', id, '{foreign}', 5, false FROM catalog.price_setting_lines WHERE document_id = '{draft}'",
            Ct));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, refused.SqlState);
        Assert.Contains("fk_price_setting_cells_price_lists", refused.ConstraintName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unposting_changes_no_other_column_of_the_header_one_case_each()
    {
        var draft = (await CreateAsync(Body(null, [_retail], "1"))).GetProperty("id").GetGuid();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE catalog.price_setting_documents SET status = 'posted', number = 'T-{Guid.NewGuid().ToString("N")[..12]}', posted_at = now(), posted_by = gen_random_uuid() WHERE id = '{draft}'",
            Ct);

        string[] changes =
        [
            "number = 'OTHER'",
            "document_date = document_date + 1",
            "comment = 'changed'",
            "zero_prices_off = NOT zero_prices_off",
            "created_by = gen_random_uuid()",
            "created_at = created_at + interval '1 day'",
            "posted_by = gen_random_uuid()",
            "posted_at = posted_at + interval '1 day'",
        ];
        foreach (var change in changes)
        {
            await RefusedAsync(
                owner,
                $"UPDATE catalog.price_setting_documents SET status = 'unposted', unposted_at = now(), unposted_by = gen_random_uuid(), {change} WHERE id = '{draft}'");
        }

        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_setting_documents WHERE id = '{draft}' AND status = 'posted'", Ct));
    }

    [Fact]
    public async Task A_line_never_moves_from_one_document_to_another()
    {
        var first = (await CreateAsync(Body(null, [_retail], "1"))).GetProperty("id").GetGuid();
        var second = (await CreateAsync(Body(null, [_retail], "2"))).GetProperty("id").GetGuid();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

        await RefusedAsync(owner, $"UPDATE catalog.price_setting_lines SET document_id = '{second}' WHERE document_id = '{first}'");

        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_setting_lines WHERE document_id = '{first}'", Ct));
    }

    [Fact]
    public async Task The_comment_of_a_document_is_kept_out_of_the_audit_trail()
    {
        var secret = $"secret-{Guid.NewGuid():N}";
        var body = new { comment = secret, priceListIds = new[] { _retail }, lines = Array.Empty<object>() };
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.PostJsonAsync(Admin, Documents, body)).StatusCode);

        var entries = await Admin.GetStringAsync("/api/audit/entries?entityType=PriceSettingDocument", Ct);

        Assert.Contains("PriceSettingDocument", entries, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, entries, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Changing_the_past_date_switch_is_audited_with_its_old_and_new_value()
    {
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(Admin, "/api/catalog/price-settings", new { allowPastDates = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(Admin, "/api/catalog/price-settings", new { allowPastDates = false })).StatusCode);

        var entries = await ReadAsync(Admin, "/api/audit/entries?entityType=PriceSettings");

        // The first switch creates the settings row (no old value), the second changes it from true to false.
        var changes = entries.GetProperty("items").EnumerateArray()
            .SelectMany(entry => entry.GetProperty("changes").EnumerateArray())
            .Where(change => change.GetProperty("field").GetString() == "AllowPastDates")
            .Select(change => (Old: change.GetProperty("old").GetString(), New: change.GetProperty("new").GetString()))
            .ToList();
        Assert.Contains(changes, change => change.Old is null && string.Equals(change.New, "true", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(changes, change => string.Equals(change.Old, "true", StringComparison.OrdinalIgnoreCase) && string.Equals(change.New, "false", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_save_without_cost_access_keeps_cost_cells_and_their_ids_removes_them_with_a_removed_row_and_refuses_the_cost_list()
    {
        var second = await CreateProductAsync();
        var created = await CreateAsync(new
        {
            comment = "m63",
            priceListIds = new[] { _retail, _cost },
            lines = new[]
            {
                new { productId = _product, cells = new[] { new { priceListId = _retail, newUnitPrice = "1" }, new { priceListId = _cost, newUnitPrice = "5" } } },
                new { productId = second, cells = new[] { new { priceListId = _retail, newUnitPrice = "2" }, new { priceListId = _cost, newUnitPrice = "6" } } },
            },
        });
        var id = created.GetProperty("id").GetGuid();
        using var member = await MemberWithAsync(["catalog.read", "catalog.write"]);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var cellsOf = $"SELECT c.id::text FROM catalog.price_setting_cells c JOIN catalog.price_setting_lines l ON l.id = c.line_id WHERE l.document_id = '{id}'";
        var kept = await TestDatabase.StringsAsync(owner, $"{cellsOf} AND l.product_id = '{_product}' ORDER BY c.id", Ct);
        Assert.Equal(2, kept.Count);

        // A row is removed: its cost cell goes with it, the other row's cells keep their ids.
        var version = (await ReadAsync(member, $"{Documents}/{id}")).GetProperty("version").GetInt32();
        var removed = await BffHarness.PutJsonAsync(
            member,
            $"{Documents}/{id}",
            new { version, comment = "m63", priceListIds = new[] { _retail }, lines = new[] { new { productId = _product, cells = new[] { new { priceListId = _retail, newUnitPrice = "1" } } } } });
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal(kept, await TestDatabase.StringsAsync(owner, $"{cellsOf} AND l.product_id = '{_product}' ORDER BY c.id", Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ({cellsOf} AND l.product_id = '{second}') x", Ct));

        // The retail column is taken off and put back: the cost column stays, and so does its cell.
        version = (await ReadAsync(member, $"{Documents}/{id}")).GetProperty("version").GetInt32();
        var off = await BffHarness.PutJsonAsync(member, $"{Documents}/{id}", new { version, comment = "m63", priceListIds = Array.Empty<Guid>(), lines = new[] { new { productId = _product, cells = Array.Empty<object>() } } });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_setting_lists WHERE document_id = '{id}' AND price_list_id = '{_cost}'", Ct));
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ({cellsOf} AND l.product_id = '{_product}' AND c.price_list_id = '{_cost}') x", Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_setting_lists WHERE document_id = '{id}' AND price_list_id = '{_retail}'", Ct));

        version = (await ReadAsync(member, $"{Documents}/{id}")).GetProperty("version").GetInt32();
        var on = await BffHarness.PutJsonAsync(member, $"{Documents}/{id}", Body(version, [_retail], "3"));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_setting_lists WHERE document_id = '{id}' AND price_list_id = '{_cost}'", Ct));
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ({cellsOf} AND l.product_id = '{_product}' AND c.price_list_id = '{_cost}') x", Ct));

        // The id of the cost list is refused on a save, as on a create.
        version = (await ReadAsync(member, $"{Documents}/{id}")).GetProperty("version").GetInt32();
        var asked = await BffHarness.PutJsonAsync(member, $"{Documents}/{id}", Body(version, [_retail, _cost], "4"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, asked.StatusCode);
    }

    [Fact]
    public async Task A_cell_update_waits_for_a_posting_transaction_and_is_then_refused()
    {
        var draft = (await CreateAsync(Body(null, [_retail], "1"))).GetProperty("id").GetGuid();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var posting = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, posting);
        await using (var post = new NpgsqlCommand(
            $"UPDATE catalog.price_setting_documents SET status = 'posted', number = 'T-{Guid.NewGuid().ToString("N")[..12]}', posted_at = now() WHERE id = '{draft}'",
            owner,
            posting))
        {
            await post.ExecuteNonQueryAsync(Ct);
        }

        // The app role, as the API writes: the guard reads the header while the posting is open, so the update queues behind it.
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        var update = TestDatabase.ExecuteAsync(
            app,
            $"UPDATE catalog.price_setting_cells SET new_unit_price = 999 WHERE line_id IN (SELECT id FROM catalog.price_setting_lines WHERE document_id = '{draft}')",
            Ct);
        await WaitForWaiterAsync(holderPid, update);
        await posting.CommitAsync(Ct);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => update);
        Assert.Equal("23001", refused.SqlState);
        Assert.Contains("catalog.price_setting_immutable", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(
            0,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_setting_cells WHERE new_unit_price = 999", Ct));
    }

    /// <summary>A draft of the test product with the same new price in every chosen list.</summary>
    private object Body(int? version, Guid[] lists, string price) => new
    {
        version,
        comment = "test",
        priceListIds = lists,
        lines = new[] { new { productId = _product, cells = lists.Select(list => new { priceListId = list, newUnitPrice = price }).ToArray() } },
    };

    private async Task<JsonElement> CreateAsync(object body)
    {
        var response = await BffHarness.PostJsonAsync(Admin, Documents, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, text);
        return BffHarness.Json(text);
    }

    private static string Code(string body) => BffHarness.Json(body).GetProperty("code").GetString()!;

    private static async Task<JsonElement> ReadAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {body}");
        return BffHarness.Json(body);
    }

    private static async Task RefusedAsync(NpgsqlConnection connection, string sql)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(async () => await TestDatabase.ExecuteAsync(connection, sql, Ct));
        Assert.Equal("23001", refused.SqlState);
        Assert.Contains("catalog.price_setting_immutable", refused.MessageText);
    }

    private async Task<Guid> CreateProductAsync()
    {
        var response = await BffHarness.PostJsonAsync(
            Admin,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = $"P{Guid.NewGuid():N}"[..9],
                    ["name"] = "Widget",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>A member of the company whose one role holds just these permissions.</summary>
    private async Task<HttpClient> MemberWithAsync(string[] permissions)
    {
        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{_company.Tenant.Value}', '{role}')",
                Ct);
            foreach (var permission in permissions)
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'",
                    Ct);
            }
        }

        var email = $"price-setting-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(Admin, email, [role])).StatusCode);
        await host.Harness.AcceptInvitationAsync(email);
        var browser = host.Harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient client, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, path);
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(client));
        return await client.SendAsync(request, Ct);
    }
}
