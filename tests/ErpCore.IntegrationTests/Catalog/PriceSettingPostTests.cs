using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// Posting and unposting a price document (GH #775, PR B2): the prices a post writes and the ones it leaves alone, the date rule, the
/// number a failed post does not burn, two posts at once, and an unpost that puts back what was replaced or refuses when a later price
/// replaced it.
/// </summary>
public sealed class PriceSettingPostTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string Documents = "/api/catalog/price-setting/documents";

    private SharedHost.Company _company = null!;

    private Guid _retail;

    private Guid _cost;

    // A coming year for the fixed clocks: the sign-in cookie expires by the fake clock and the test client reads it by the real one.
    private static readonly int Year = DateTime.UtcNow.Year + 1;

    private HttpClient Admin => _company.Browser;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await host.OpenCompanyAsync("price-setting-post");
        await ReadListsAsync();
    }

    private async Task ReadListsAsync()
    {
        var lists = (await ReadAsync(Admin, "/api/catalog/price-lists")).EnumerateArray().ToList();
        _retail = lists.Single(list => list.GetProperty("name").GetString() == "Sales").GetProperty("id").GetGuid();
        _cost = lists.Single(list => list.GetProperty("name").GetString() == "Cost").GetProperty("id").GetGuid();
    }

    public ValueTask DisposeAsync()
    {
        Admin.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_post_writes_one_price_per_filled_cell_from_the_document_date_and_leaves_the_earlier_price_alone()
    {
        var (a, b, c) = (await ProductAsync(), await ProductAsync(), await ProductAsync());
        var today = Today();
        var date = today.AddDays(10);
        Assert.Equal(HttpStatusCode.OK, (await PutPriceAsync(_retail, a, "5", today)).StatusCode);

        // a has a price, b has an empty cell and c holds a zero while zero prices are off.
        var draft = await CreateAsync(date, zeroPricesOff: true, [(a, "9.5"), (c, "0")]);

        // b has a row of its own with an empty cell, as a half-filled sheet leaves it: a post writes nothing for it.
        var emptyLine = Guid.NewGuid();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO catalog.price_setting_lines (id, tenant_id, document_id, product_id, row_no) VALUES ('{emptyLine}', '{_company.Tenant.Value}', '{draft}', '{b}', 9)",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO catalog.price_setting_cells (id, tenant_id, line_id, price_list_id, new_unit_price, had_previous_row) VALUES (gen_random_uuid(), '{_company.Tenant.Value}', '{emptyLine}', '{_retail}', NULL, false)",
            Ct);
        var posted = await PostAsync(draft);

        Assert.Equal("posted", posted.GetProperty("status").GetString());
        Assert.StartsWith("PRS", posted.GetProperty("number").GetString(), StringComparison.Ordinal);
        Assert.Equal(1, await CountItemsAsync(owner, a, date, "unit_price = 9.5", draft));
        Assert.Equal(1, await CountItemsAsync(owner, a, today, "unit_price = 5 AND source_document_id IS NULL", null));
        Assert.Equal(0, await CountItemsAsync(owner, b, date, "true", null));
        Assert.Equal(0, await CountItemsAsync(owner, c, date, "true", null));

        // The same zero, with the choice off, is a price.
        var zero = await CreateAsync(date, zeroPricesOff: false, [(c, "0")]);
        await PostAsync(zero);
        Assert.Equal(1, await CountItemsAsync(owner, c, date, "unit_price = 0", zero));

        // The empty cell and the switched-off zero wrote no row, so the unpost of the first document asks for none of them.
        await UnpostAsync(draft);
        Assert.Equal(0, await CountItemsAsync(owner, a, date, "true", null));
        Assert.Equal(1, await CountItemsAsync(owner, c, date, "unit_price = 0", zero));

        // Only a zero, with zero prices off, is nothing to post.
        var nothing = await CreateAsync(date, zeroPricesOff: true, [(c, "0")]);
        var refused = await BffHarness.PostJsonAsync(Admin, $"{Documents}/{nothing}/post", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal("draft", (await ReadAsync(Admin, $"{Documents}/{nothing}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_date_before_today_is_refused_with_its_path_unless_the_company_allows_it_and_a_refused_post_burns_no_number()
    {
        var product = await ProductAsync();
        var first = await PostAsync(await CreateAsync(Today().AddDays(20), true, [(product, "1")]));

        var past = await CreateAsync(Today().AddDays(-1), true, [(product, "2")]);
        var refused = await BffHarness.PostJsonAsync(Admin, $"{Documents}/{past}/post", new { });
        var body = await refused.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal("catalog.price_date_past", Code(body));
        Assert.Contains("/documentDate", body, StringComparison.Ordinal);
        Assert.Equal("draft", (await ReadAsync(Admin, $"{Documents}/{past}")).GetProperty("status").GetString());

        var second = await PostAsync(await CreateAsync(Today().AddDays(21), true, [(product, "3")]));
        Assert.Equal(Serial(first) + 1, Serial(second));

        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(Admin, "/api/catalog/price-settings", new { allowPastDates = true })).StatusCode);
        try
        {
            Assert.Equal("posted", (await PostAsync(past)).GetProperty("status").GetString());
        }
        finally
        {
            await BffHarness.PutJsonAsync(Admin, "/api/catalog/price-settings", new { allowPastDates = false });
        }
    }

    [Fact]
    public async Task A_second_post_of_a_document_is_409_and_two_posts_at_once_are_one_post_and_one_number()
    {
        var product = await ProductAsync();
        var draft = await CreateAsync(Today().AddDays(30), true, [(product, "4")]);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, held);
        await using (var take = new NpgsqlCommand($"SELECT pg_advisory_xact_lock(hashtext('catalog.prices:' || '{_company.Tenant.Value}'))", owner, held))
        {
            await take.ExecuteNonQueryAsync(Ct);
        }

        var one = BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { });
        var two = BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { });
        await WaitForWaitersAsync(holderPid, 2, one, two);
        await held.CommitAsync(Ct);

        var answers = new[] { await one, await two };
        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.OK);
        var lost = Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("catalog.price_setting.not_draft", Code(await lost.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_list_items WHERE source_document_id = '{draft}'", Ct));

        var again = await BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task A_post_that_names_an_older_version_is_409_and_writes_no_price()
    {
        var product = await ProductAsync();
        var date = Today().AddDays(32);
        var draft = await CreateAsync(date, true, [(product, "4")]);
        var seen = (await ReadAsync(Admin, $"{Documents}/{draft}")).GetProperty("version").GetInt32();

        // Another window saves a different price.
        var changed = await BffHarness.PutJsonAsync(Admin, $"{Documents}/{draft}", new
        {
            documentDate = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            comment = "changed elsewhere",
            zeroPricesOff = true,
            priceListIds = new[] { _retail },
            lines = new[] { new { productId = product, cells = new[] { new { priceListId = _retail, newUnitPrice = "40" } } } },
            version = seen,
        });
        Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(Ct));

        var refused = await BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { version = seen });
        var body = await refused.Content.ReadAsStringAsync(Ct);
        Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
        Assert.Equal("catalog.write_contended", Code(body));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(0, await CountItemsAsync(owner, product, date, "true", null));

        // After a refresh the same window posts what it now sees.
        var current = await ReadAsync(Admin, $"{Documents}/{draft}");
        Assert.Equal("draft", current.GetProperty("status").GetString());
        var posted = await BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { version = current.GetProperty("version").GetInt32() });
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        Assert.Equal(1, await CountItemsAsync(owner, product, date, "unit_price = 40", draft));
    }

    [Fact]
    public async Task A_post_with_no_body_at_all_posts_the_document_as_the_price_screen_does()
    {
        var product = await ProductAsync();
        var date = Today().AddDays(34);
        var draft = await CreateAsync(date, true, [(product, "4")]);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Documents}/{draft}/post");
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(Admin));
        var posted = await Admin.SendAsync(request, Ct);

        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(1, await CountItemsAsync(owner, product, date, "unit_price = 4", draft));
    }

    [Fact]
    public async Task A_document_changed_while_its_post_waits_for_the_row_is_409()
    {
        var product = await ProductAsync();
        var draft = await CreateAsync(Today().AddDays(33), true, [(product, "4")]);
        var seen = (await ReadAsync(Admin, $"{Documents}/{draft}")).GetProperty("version").GetInt32();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, held);
        await using (var change = new NpgsqlCommand($"UPDATE catalog.price_setting_documents SET version = version + 1 WHERE id = '{draft}'", owner, held))
        {
            Assert.Equal(1, await change.ExecuteNonQueryAsync(Ct));
        }

        var request = BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { version = seen });
        await WaitForWaitersAsync(holderPid, 1, request);
        await held.CommitAsync(Ct);

        var answered = await request;
        var body = await answered.Content.ReadAsStringAsync(Ct);
        Assert.True(answered.StatusCode == HttpStatusCode.Conflict, body);
        Assert.Equal("catalog.write_contended", Code(body));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_list_items WHERE source_document_id = '{draft}'", Ct));
    }

    [Fact]
    public async Task A_post_waits_for_the_header_row_and_then_finds_the_document_posted()
    {
        var product = await ProductAsync();
        var draft = await CreateAsync(Today().AddDays(31), true, [(product, "4")]);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, held);
        await using (var lockRow = new NpgsqlCommand($"SELECT 1 FROM catalog.price_setting_documents WHERE id = '{draft}' FOR UPDATE", owner, held))
        {
            await lockRow.ExecuteScalarAsync(Ct);
        }

        await using (var post = new NpgsqlCommand(
            $"UPDATE catalog.price_setting_documents SET status = 'posted', number = 'T-{Guid.NewGuid().ToString("N")[..12]}', posted_at = now(), version = version + 1 WHERE id = '{draft}'",
            owner,
            held))
        {
            await post.ExecuteNonQueryAsync(Ct);
        }

        var request = BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { });
        await WaitForWaitersAsync(holderPid, 1, request);
        await held.CommitAsync(Ct);

        var answered = await request;
        Assert.Equal(HttpStatusCode.Conflict, answered.StatusCode);
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_list_items WHERE source_document_id = '{draft}'", Ct));
    }

    [Fact]
    public async Task An_unpost_puts_back_what_each_post_replaced_in_the_order_they_are_undone_and_removes_a_row_that_replaced_nothing()
    {
        var product = await ProductAsync();
        var today = Today();
        await PutPriceAsync(_retail, product, "1", today);

        // Two documents of one day are refused now (decision 173), but a company may still have them from before: B is posted for the
        // next day and then set back as the old rule left it, over A's row.
        var a = await CreateAsync(today, true, [(product, "2")]);
        var postedA = await PostAsync(a);
        var b = await CreateAsync(today.AddDays(1), true, [(product, "3")]);
        var postedB = await PostAsync(b);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await OldDataAsync(
            owner,
            $"DELETE FROM catalog.price_list_items WHERE source_document_id = '{a}'",
            $"UPDATE catalog.price_list_items SET valid_from = '{today:yyyy-MM-dd}'::date WHERE source_document_id = '{b}'",
            $"UPDATE catalog.price_setting_documents SET document_date = '{today:yyyy-MM-dd}'::date WHERE id = '{b}'",
            $"UPDATE catalog.price_setting_cells SET had_previous_row = true, previous_unit_price = 2, previous_source_document_id = '{a}' WHERE line_id IN (SELECT id FROM catalog.price_setting_lines WHERE document_id = '{b}')");

        // A's row was replaced by B on the same date: A cannot be undone, and nothing changes.
        var blocked = await UnpostRawAsync(a);
        var blockedBody = await blocked.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("catalog.price_setting.price_changed_later", Code(blockedBody));
        Assert.Contains(postedB.GetProperty("number").GetString()!, blockedBody, StringComparison.Ordinal);
        Assert.Equal(1, await CountItemsAsync(owner, product, today, "unit_price = 3", b));
        Assert.Equal("posted", (await ReadAsync(Admin, $"{Documents}/{a}")).GetProperty("status").GetString());

        // B, then A: each restores the price and the document that held the row before it.
        await UnpostAsync(b);
        Assert.Equal(1, await CountItemsAsync(owner, product, today, "unit_price = 2", a));
        var unposted = await UnpostAsync(a);
        Assert.Equal(1, await CountItemsAsync(owner, product, today, "unit_price = 1 AND source_document_id IS NULL", null));
        Assert.Equal("unposted", unposted.GetProperty("status").GetString());
        Assert.Equal(postedA.GetProperty("number").GetString(), unposted.GetProperty("number").GetString());
        Assert.Equal(JsonValueKind.String, unposted.GetProperty("unpostedAt").ValueKind);

        // A row the post added is removed; an unposted document is never unposted or posted again.
        var later = await CreateAsync(today.AddDays(40), true, [(product, "8")]);
        await PostAsync(later);
        Assert.Equal(1, await CountItemsAsync(owner, product, today.AddDays(40), "unit_price = 8", later));
        await UnpostAsync(later);
        Assert.Equal(0, await CountItemsAsync(owner, product, today.AddDays(40), "true", null));
        Assert.Equal(HttpStatusCode.Conflict, (await UnpostRawAsync(later)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await BffHarness.PostJsonAsync(Admin, $"{Documents}/{later}/post", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await UnpostRawAsync(await CreateAsync(today.AddDays(41), true, [(product, "1")]))).StatusCode);
    }

    [Fact]
    public async Task An_unpost_is_refused_when_the_single_price_route_replaced_the_row_and_leaves_the_price_as_it_is()
    {
        var product = await ProductAsync();
        var date = Today().AddDays(50);
        var draft = await CreateAsync(date, true, [(product, "4")]);
        await PostAsync(draft);

        // The card may no longer do this (decision 173); a company may still have such a row from before.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await OldDataAsync(owner, $"UPDATE catalog.price_list_items SET unit_price = 6, source_document_id = NULL WHERE source_document_id = '{draft}'");

        var refused = await UnpostRawAsync(draft);
        var body = await refused.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("catalog.price_setting.price_changed_later", Code(body));
        Assert.Contains("product card", body, StringComparison.Ordinal);
        Assert.Equal(1, await CountItemsAsync(owner, product, date, "unit_price = 6 AND source_document_id IS NULL", null));
    }

    [Fact]
    public async Task Posting_and_unposting_need_catalog_prices_post_and_a_cost_list_needs_the_cost_right()
    {
        var product = await ProductAsync();
        var draft = await CreateAsync(Today().AddDays(60), true, [(product, "4")]);
        using var writer = await MemberWithAsync(["catalog.read", "catalog.write"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await BffHarness.PostJsonAsync(writer, $"{Documents}/{draft}/post", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await BffHarness.PostJsonAsync(writer, $"{Documents}/{draft}/unpost", new { })).StatusCode);

        var withCost = await CreateAsync(Today().AddDays(61), true, [(product, "4")], [_retail, _cost]);
        using var poster = await MemberWithAsync(["catalog.read", "catalog.write", "catalog.prices.post"]);
        var refused = await BffHarness.PostJsonAsync(poster, $"{Documents}/{withCost}/post", new { });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("catalog.price_setting.cost_forbidden", Code(await refused.Content.ReadAsStringAsync(Ct)));
        Assert.Equal("draft", (await ReadAsync(Admin, $"{Documents}/{withCost}")).GetProperty("status").GetString());

        using var costReader = await MemberWithAsync(["catalog.read", "catalog.write", "catalog.prices.post", "inventory.cost.read"]);
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PostJsonAsync(costReader, $"{Documents}/{withCost}/post", new { })).StatusCode);

        var kept = await BffHarness.PostJsonAsync(poster, $"{Documents}/{withCost}/unpost", new { });
        Assert.Equal(HttpStatusCode.Forbidden, kept.StatusCode);
        Assert.Equal("catalog.price_setting.cost_forbidden", Code(await kept.Content.ReadAsStringAsync(Ct)));
        Assert.Equal("posted", (await ReadAsync(Admin, $"{Documents}/{withCost}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_post_and_an_unpost_of_another_companys_document_find_nothing_and_change_nothing()
    {
        var product = await ProductAsync();
        var draft = await CreateAsync(Today().AddDays(62), true, [(product, "4")]);
        var posted = await CreateAsync(Today().AddDays(63), true, [(product, "5")]);
        await PostAsync(posted);
        var other = await host.OpenCompanyAsync("price-setting-post-other");
        using var stranger = other.Browser;

        foreach (var path in new[] { $"{Documents}/{draft}/post", $"{Documents}/{posted}/unpost" })
        {
            var answered = await BffHarness.PostJsonAsync(stranger, path, new { });
            Assert.Equal(HttpStatusCode.NotFound, answered.StatusCode);
            Assert.Equal("catalog.price_setting.not_found", Code(await answered.Content.ReadAsStringAsync(Ct)));
        }

        Assert.Equal("draft", (await ReadAsync(Admin, $"{Documents}/{draft}")).GetProperty("status").GetString());
        Assert.Equal("posted", (await ReadAsync(Admin, $"{Documents}/{posted}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task At_two_in_the_morning_of_1_January_in_Baku_the_number_and_the_date_rule_are_of_the_new_year()
    {
        // 22:00 UTC on 31 December is 02:00 on 1 January in Baku.
        await using var clocked = await StartCompanyAtAsync(new DateTimeOffset(Year, 12, 31, 22, 0, 0, TimeSpan.Zero), "Asia/Baku");
        var product = await ProductAsync();
        var (oldYear, newYear) = (new DateOnly(Year, 12, 31), new DateOnly(Year + 1, 1, 1));

        var posted = await PostAsync(await CreateAsync(newYear, true, [(product, "1")]));
        Assert.Contains($"{Year + 1}", posted.GetProperty("number").GetString(), StringComparison.Ordinal);

        var earlier = await CreateAsync(oldYear, true, [(product, "2")]);
        var check = await ReadAsync(Admin, $"{Documents}/{earlier}/check");
        Assert.Contains(check.GetProperty("faults").EnumerateArray(), fault => fault.GetProperty("kind").GetString() == "date_past");
        var refused = await BffHarness.PostJsonAsync(Admin, $"{Documents}/{earlier}/post", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal("catalog.price_date_past", Code(await refused.Content.ReadAsStringAsync(Ct)));
    }

    [Fact]
    public async Task At_two_in_the_morning_of_1_January_in_Baku_a_price_on_the_card_starts_on_1_January_at_the_earliest()
    {
        await using var clocked = await StartCompanyAtAsync(new DateTimeOffset(Year, 12, 31, 22, 0, 0, TimeSpan.Zero), "Asia/Baku");
        var product = await ProductAsync();

        var refused = await PutPriceAsync(_retail, product, "2", new DateOnly(Year, 12, 31));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal("catalog.price_date_past", Code(await refused.Content.ReadAsStringAsync(Ct)));

        Assert.Equal(HttpStatusCode.OK, (await PutPriceAsync(_retail, product, "2", new DateOnly(Year + 1, 1, 1))).StatusCode);
    }

    [Fact]
    public async Task A_post_takes_the_number_and_the_time_of_the_year_it_posts_in_also_when_it_waited_across_New_Year()
    {
        // 22:59 UTC on 31 December is 23:59 in Warsaw, the company's zone.
        await using var clocked = await StartCompanyAtAsync(new DateTimeOffset(Year, 12, 31, 22, 59, 0, TimeSpan.Zero));
        var product = await ProductAsync();
        var old = await PostAsync(await CreateAsync(new DateOnly(Year + 1, 1, 10), true, [(product, "1")]));
        Assert.Contains($"{Year}", old.GetProperty("number").GetString(), StringComparison.Ordinal);

        var draft = await CreateAsync(new DateOnly(Year + 1, 1, 11), true, [(product, "2")]);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, held);
        await using (var take = new NpgsqlCommand($"SELECT pg_advisory_xact_lock(hashtext('catalog.prices:' || '{_company.Tenant.Value}'))", owner, held))
        {
            await take.ExecuteNonQueryAsync(Ct);
        }

        var request = PostAsync(draft);
        await WaitForWaitersAsync(holderPid, 1, request);
        clocked.Clock.Advance(TimeSpan.FromMinutes(2));
        await held.CommitAsync(Ct);

        var posted = await request;
        Assert.Contains($"{Year + 1}", posted.GetProperty("number").GetString(), StringComparison.Ordinal);
        Assert.StartsWith($"{Year}-12-31T23:01", posted.GetProperty("postedAt").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_post_audits_one_row_per_written_price_naming_who_and_the_unpost_names_who()
    {
        var product = await ProductAsync();
        var date = Today().AddDays(70);
        var draft = await CreateAsync(date, true, [(product, "11.1111")]);
        await PostAsync(draft);
        var audit = await Admin.GetStringAsync("/api/audit/entries?entityType=PriceListItem", Ct);
        Assert.Contains("11.1111", audit, StringComparison.Ordinal);

        await UnpostAsync(draft);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{_company.Tenant.Value}' AND entity_type = 'PriceSettingDocument' AND entity_id = '{draft}' AND changes::text LIKE '%unposted%' AND user_id IS NOT NULL",
                Ct));
    }

    [Fact]
    public async Task A_back_dated_post_that_waits_for_the_lock_reads_the_setting_as_it_stands_after_it()
    {
        var product = await ProductAsync();
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PutJsonAsync(Admin, "/api/catalog/price-settings", new { allowPastDates = true })).StatusCode);
        var draft = await CreateAsync(Today().AddDays(-3), true, [(product, "4")]);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, held);
        await using (var take = new NpgsqlCommand($"SELECT pg_advisory_xact_lock(hashtext('catalog.prices:' || '{_company.Tenant.Value}'))", owner, held))
        {
            await take.ExecuteNonQueryAsync(Ct);
        }

        var request = BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { });
        await WaitForWaitersAsync(holderPid, 1, request);
        await using (var off = new NpgsqlCommand($"UPDATE catalog.price_settings SET allow_past_dates = false WHERE tenant_id = '{_company.Tenant.Value}'", owner, held))
        {
            await off.ExecuteNonQueryAsync(Ct);
        }

        await held.CommitAsync(Ct);

        var answered = await request;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, answered.StatusCode);
        Assert.Equal("catalog.price_date_past", Code(await answered.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_list_items WHERE source_document_id = '{draft}'", Ct));
    }

    [Fact]
    public async Task A_single_price_queued_behind_a_post_of_the_same_date_is_refused_and_the_post_stays()
    {
        var product = await ProductAsync();
        var date = Today().AddDays(90);
        await PutPriceAsync(_retail, product, "1", date);
        var draft = await CreateAsync(date, true, [(product, "2")]);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, held);
        await using (var take = new NpgsqlCommand($"SELECT pg_advisory_xact_lock(hashtext('catalog.prices:' || '{_company.Tenant.Value}'))", owner, held))
        {
            await take.ExecuteNonQueryAsync(Ct);
        }

        // The post queues first and the card second (the lock is first come, first served); the card reads its row only after the lock.
        var post = BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { });
        await WaitForWaitersAsync(holderPid, 1, post);
        var card = PutPriceAsync(_retail, product, "3", date);
        await WaitForWaitersAsync(holderPid, 2, post, card);
        await held.CommitAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, (await post).StatusCode);
        var late = await card;
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal("catalog.price_setting.already_set", Code(await late.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(1, await CountItemsAsync(owner, product, date, "unit_price = 2", draft));
        await UnpostAsync(draft);
        Assert.Equal(1, await CountItemsAsync(owner, product, date, "unit_price = 1 AND source_document_id IS NULL", null));
    }

    [Fact]
    public async Task A_draft_change_and_a_draft_delete_queued_behind_a_post_find_the_document_posted()
    {
        var product = await ProductAsync();
        var draft = await CreateAsync(Today().AddDays(95), true, [(product, "2")]);
        var version = (await ReadAsync(Admin, $"{Documents}/{draft}")).GetProperty("version").GetInt32();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        var holderPid = await HolderPidAsync(owner, held);
        await using (var lockRow = new NpgsqlCommand($"SELECT 1 FROM catalog.price_setting_documents WHERE id = '{draft}' FOR UPDATE", owner, held))
        {
            await lockRow.ExecuteScalarAsync(Ct);
        }

        var post = BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { });
        await WaitForWaitersAsync(holderPid, 1, post);
        var change = BffHarness.PutJsonAsync(
            Admin,
            $"{Documents}/{draft}",
            new { version, comment = "late", priceListIds = new[] { _retail }, lines = new[] { new { productId = product, cells = new[] { new { priceListId = _retail, newUnitPrice = "9" } } } } });
        await WaitForWaitersAsync(holderPid, 2, post, change);
        var delete = DeleteAsync(Admin, $"{Documents}/{draft}");
        await WaitForWaitersAsync(holderPid, 3, post, change, delete);
        await held.CommitAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, (await post).StatusCode);
        var changed = await change;
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("catalog.price_setting.not_draft", Code(await changed.Content.ReadAsStringAsync(Ct)));
        var deleted = await delete;
        Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
        Assert.Equal("catalog.price_setting.not_draft", Code(await deleted.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_list_items WHERE source_document_id = '{draft}' AND unit_price = 2", Ct));
    }

    /// <summary>Measures a post of 20 000 prices (5000 products by 4 lists, the plan's ceiling): the time and the audit rows it writes.</summary>
    [Fact]
    public async Task A_post_of_20000_prices_finishes_and_its_time_and_audit_volume_are_measured()
    {
        var seed = await ProductAsync();
        var lists = new List<Guid> { _retail };
        for (var i = 0; i < 3; i++)
        {
            var response = await BffHarness.PostJsonAsync(Admin, "/api/catalog/price-lists", new { name = $"Volume {i} {Guid.NewGuid():N}"[..20] });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
            lists.Add((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
        }

        var tenant = _company.Tenant.Value;
        var draft = await CreateAsync(Today().AddDays(80), true, [(seed, "1")], [.. lists]);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"CREATE TEMP TABLE volume_products AS SELECT p.*, g AS n FROM catalog.products p CROSS JOIN generate_series(1, 4999) g WHERE p.id = '{seed}'", Ct);
        await TestDatabase.ExecuteAsync(owner, "UPDATE volume_products SET id = gen_random_uuid(), code = 'V' || n", Ct);
        // The database computes some columns itself and takes no value for them, so the copy names the others.
        var columns = string.Join(", ", await TestDatabase.StringsAsync(
            owner,
            "SELECT quote_ident(column_name) FROM information_schema.columns WHERE table_schema = 'catalog' "
            + "AND table_name = 'products' AND is_generated = 'NEVER' ORDER BY ordinal_position",
            Ct));
        await TestDatabase.ExecuteAsync(owner, $"INSERT INTO catalog.products ({columns}) SELECT {columns} FROM volume_products", Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO catalog.price_setting_lines (id, tenant_id, document_id, product_id, row_no) SELECT gen_random_uuid(), '{tenant}', '{draft}', p.id, 1 + row_number() OVER (ORDER BY p.code) FROM catalog.products p WHERE p.tenant_id = '{tenant}' AND p.id <> '{seed}' AND p.code LIKE 'V%'",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO catalog.price_setting_cells (id, tenant_id, line_id, price_list_id, new_unit_price, had_previous_row) SELECT gen_random_uuid(), '{tenant}', l.id, s.price_list_id, 7.25, false FROM catalog.price_setting_lines l JOIN catalog.price_setting_lists s ON s.document_id = l.document_id WHERE l.document_id = '{draft}' AND l.product_id <> '{seed}'",
            Ct);
        var cells = await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_setting_cells c JOIN catalog.price_setting_lines l ON l.id = c.line_id WHERE l.document_id = '{draft}'", Ct);
        var auditBefore = await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{tenant}'", Ct);

        var clock = Stopwatch.StartNew();
        var response2 = await BffHarness.PostJsonAsync(Admin, $"{Documents}/{draft}/post", new { });
        clock.Stop();
        var text = await response2.Content.ReadAsStringAsync(Ct);
        Assert.True(response2.StatusCode == HttpStatusCode.OK, text[..Math.Min(text.Length, 500)]);

        var items = await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_list_items WHERE source_document_id = '{draft}'", Ct);
        var auditAfter = await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{tenant}'", Ct);
        var bytes = await TestDatabase.CountAsync(owner, $"SELECT coalesce(sum(pg_column_size(e.*)), 0) FROM audit.entries e WHERE tenant_id = '{tenant}'", Ct);
        var line = string.Create(CultureInfo.InvariantCulture, $"PRICE-POST-MEASURE cells={cells} written={items} ms={clock.ElapsedMilliseconds} auditRows={auditAfter - auditBefore} auditBytesTotal={bytes}");
        Console.WriteLine(line);
        Assert.Equal(cells, items);

        // A later document with every one of these prices: the read that finds it stays quick.
        var later = await CreateAsync(Today().AddDays(81), true, [(seed, "1")], [.. lists]);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO catalog.price_setting_lines (id, tenant_id, document_id, product_id, row_no) SELECT gen_random_uuid(), '{tenant}', '{later}', product_id, row_no FROM catalog.price_setting_lines WHERE document_id = '{draft}' AND product_id <> '{seed}'",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO catalog.price_setting_cells (id, tenant_id, line_id, price_list_id, new_unit_price, had_previous_row) SELECT gen_random_uuid(), '{tenant}', l.id, s.price_list_id, 7.25, false FROM catalog.price_setting_lines l JOIN catalog.price_setting_lists s ON s.document_id = l.document_id WHERE l.document_id = '{later}' AND l.product_id <> '{seed}'",
            Ct);
        host.Harness.Clock.Advance(TimeSpan.FromSeconds(1));
        await PostAsync(later);
        clock.Restart();
        Assert.Equal(later, (await ReadAsync(Admin, $"{Documents}/{draft}")).GetProperty("next").GetProperty("id").GetGuid());
        clock.Stop();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"PRICE-NEXT-MEASURE ms={clock.ElapsedMilliseconds}"));
        Assert.True(clock.Elapsed < TestTimeouts.Scaled(TimeSpan.FromSeconds(5)), $"reading the document took {clock.ElapsedMilliseconds} ms");
    }

    private async Task<Guid> CreateAsync(DateOnly date, bool zeroPricesOff, (Guid Product, string Price)[] rows, Guid[]? lists = null)
    {
        lists ??= [_retail];
        var response = await BffHarness.PostJsonAsync(
            Admin,
            Documents,
            new
            {
                documentDate = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                comment = "post test",
                zeroPricesOff,
                priceListIds = lists,
                lines = rows.Select(row => new { productId = row.Product, cells = lists.Select(list => new { priceListId = list, newUnitPrice = row.Price }).ToArray() }).ToArray(),
            });
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, text);
        return BffHarness.Json(text).GetProperty("id").GetGuid();
    }

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient client, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, path);
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(client));
        return await client.SendAsync(request, Ct);
    }

    private async Task<JsonElement> PostAsync(Guid id)
    {
        var response = await BffHarness.PostJsonAsync(Admin, $"{Documents}/{id}/post", new { });
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return BffHarness.Json(text);
    }

    private Task<HttpResponseMessage> UnpostRawAsync(Guid id) => BffHarness.PostJsonAsync(Admin, $"{Documents}/{id}/unpost", new { });

    private async Task<JsonElement> UnpostAsync(Guid id)
    {
        var response = await UnpostRawAsync(id);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return BffHarness.Json(text);
    }

    private Task<HttpResponseMessage> PutPriceAsync(Guid list, Guid product, string price, DateOnly validFrom) =>
        BffHarness.PutJsonAsync(
            Admin,
            $"/api/catalog/price-lists/{list}/items",
            new { productId = product, unitPrice = price, validFrom = validFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });

    /// <summary>Rows as the rule before decision 173 left them, written with the guards off: no route makes them any more.</summary>
    private static async Task OldDataAsync(NpgsqlConnection owner, params string[] statements)
    {
        await using var transaction = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, "SET LOCAL session_replication_role = replica", Ct);
        foreach (var statement in statements)
        {
            await TestDatabase.ExecuteAsync(owner, statement, Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private async Task<long> CountItemsAsync(NpgsqlConnection owner, Guid product, DateOnly date, string where, Guid? source) =>
        await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM catalog.price_list_items WHERE tenant_id = '{_company.Tenant.Value}' AND price_list_id = '{_retail}' AND product_id = '{product}' AND valid_from = '{date:yyyy-MM-dd}'::date AND {where}"
            + (source is { } id ? $" AND source_document_id = '{id}'" : string.Empty),
            Ct);

    /// <summary>The company's day on the host's clock, not the machine's: that clock stands still from the class's start, so a run across midnight stays the same.</summary>
    private DateOnly Today() => CompanyTime.Today(host.Harness.Clock.UtcNow, CompanyTime.DefaultZone("PL"));

    /// <summary>A host of its own, started at the given instant, with a new company: the helpers of this class then work in it.</summary>
    private async Task<BffHarness> StartCompanyAtAsync(DateTimeOffset now, string? timeZone = null)
    {
        var clocked = new BffHarness(postgres, now: now);
        await clocked.InitializeAsync();
        var admin = $"price-clock-{Guid.NewGuid():N}@example.com";
        var tenant = await clocked.SignUpAsync(admin, "Acme");
        await clocked.ConfirmAsync(admin);
        var browser = clocked.NewBrowser();
        await BffHarness.LoginAsync(browser, admin);
        Admin.Dispose();
        _company = new SharedHost.Company(tenant, browser, admin);
        if (timeZone is not null)
        {
            Assert.True((await BffHarness.PutJsonAsync(Admin, "/api/identity/company/time-zone", new { timeZone })).IsSuccessStatusCode);
        }

        await ReadListsAsync();
        return clocked;
    }

    private static int Serial(JsonElement posted) =>
        int.Parse(new string(posted.GetProperty("number").GetString()!.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray()), CultureInfo.InvariantCulture);

    private static string Code(string body) => BffHarness.Json(body).GetProperty("code").GetString()!;

    private static async Task<JsonElement> ReadAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {body}");
        return BffHarness.Json(body);
    }

    private static async Task<int> HolderPidAsync(NpgsqlConnection holder, NpgsqlTransaction transaction)
    {
        await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", holder, transaction);
        return (int)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>Waits until at least <paramref name="count"/> backends are blocked by the holder or, in a queue, by a backend that is, and fails at once if a request answered without waiting.</summary>
    private async Task WaitForWaitersAsync(int holderPid, int count, params Task[] requests)
    {
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct =>
            {
                if (requests.Any(request => request.IsCompleted))
                {
                    throw new InvalidOperationException("A request finished without waiting for the lock.");
                }

                await using var command = new NpgsqlCommand(
                    "WITH RECURSIVE queue(pid) AS (SELECT pid FROM pg_stat_activity WHERE datname = current_database() AND @holder = ANY(pg_blocking_pids(pid)) "
                    + "UNION SELECT a.pid FROM pg_stat_activity a JOIN queue q ON q.pid = ANY(pg_blocking_pids(a.pid))) SELECT count(*) FROM queue",
                    watcher);
                command.Parameters.AddWithValue("holder", holderPid);
                return (long)(await command.ExecuteScalarAsync(ct))!;
            },
            waiting => waiting >= count,
            $"{count} requests waiting on the lock",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)),
            describe: waiting => $"waiting backends={waiting}");
    }

    private async Task<Guid> ProductAsync()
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

        var email = $"price-post-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(Admin, email, [role])).StatusCode);
        await host.Harness.AcceptInvitationAsync(email);
        var browser = host.Harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }
}
