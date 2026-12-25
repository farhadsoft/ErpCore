using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Metadata;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The write side of a company's VAT rate settings (ADR-0009): <c>PUT /api/catalog/vat-rates/{code}</c> with each of its
/// rules and error codes, the product rule for a switched-off rate, the audit entries, and the per-company lock every write takes.
/// The company is Azerbaijani, so its legal rates are 18, 0, zw and np.
/// </summary>
public sealed class VatRateSettingsWriteTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private BffHarness _harness = null!;
    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"vat-write-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Üçüncü MMC", country: "AZ", currency: "AZN");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_admin_switches_a_rate_off_and_on_again()
    {
        var off = await PutAsync("zw", isEnabled: false, isDefault: false);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var body = await off.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("zw", body.GetProperty("code").GetString());
        Assert.False(body.GetProperty("isEnabled").GetBoolean());
        Assert.False((await RatesAsync())["zw"].GetProperty("isEnabled").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, (await PutAsync("zw", isEnabled: true, isDefault: false)).StatusCode);
        Assert.True((await RatesAsync())["zw"].GetProperty("isEnabled").GetBoolean());
    }

    [Fact]
    public async Task A_switched_off_rate_is_stored_as_off_through_ef_for_a_company_with_no_row()
    {
        // The PUT must store the false it was given for a company with no row (proved by making VatRateSetting.Create store true).
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM catalog.vat_rate_settings WHERE tenant_id = '{0}'"));

        Assert.Equal(HttpStatusCode.OK, (await PutAsync("np", isEnabled: false, isDefault: false)).StatusCode);

        Assert.Equal(
            ["np|false|false"],
            await StringsAsync(
                "SELECT rate_code || '|' || is_enabled::text || '|' || is_default::text FROM catalog.vat_rate_settings WHERE tenant_id = '{0}'"));
    }

    [Fact]
    public async Task A_rate_the_country_does_not_have_is_404_catalog_vat_rate_unknown()
    {
        var response = await PutAsync("23", isEnabled: false, isDefault: false);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "catalog.vat_rate_unknown");
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM catalog.vat_rate_settings WHERE tenant_id = '{0}'"));
    }

    [Fact]
    public async Task A_default_that_is_not_offered_is_422_catalog_vat_default_must_be_enabled()
    {
        var response = await PutAsync("18", isEnabled: false, isDefault: true);

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "catalog.vat_default_must_be_enabled");
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM catalog.vat_rate_settings WHERE tenant_id = '{0}'"));
    }

    [Fact]
    public async Task The_default_cannot_be_switched_off_409_catalog_vat_default_in_use()
    {
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("18", isEnabled: true, isDefault: true)).StatusCode);

        var response = await PutAsync("18", isEnabled: false, isDefault: false);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "catalog.vat_default_in_use");
        var rates = await RatesAsync();
        Assert.True(rates["18"].GetProperty("isEnabled").GetBoolean());
        Assert.True(rates["18"].GetProperty("isDefault").GetBoolean());
    }

    [Fact]
    public async Task The_last_offered_rate_cannot_be_switched_off_409_catalog_vat_last_rate()
    {
        foreach (var code in new[] { "0", "zw", "np" })
        {
            Assert.Equal(HttpStatusCode.OK, (await PutAsync(code, isEnabled: false, isDefault: false)).StatusCode);
        }

        var response = await PutAsync("18", isEnabled: false, isDefault: false);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "catalog.vat_last_rate");
        Assert.True((await RatesAsync())["18"].GetProperty("isEnabled").GetBoolean());
    }

    [Fact]
    public async Task A_new_default_clears_the_old_one_and_leaves_exactly_one_default()
    {
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("18", isEnabled: true, isDefault: true)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await PutAsync("0", isEnabled: true, isDefault: true)).StatusCode);

        Assert.Equal(
            ["0"],
            await StringsAsync("SELECT rate_code FROM catalog.vat_rate_settings WHERE tenant_id = '{0}' AND is_default"));
        Assert.Equal(["0"], (await RatesAsync()).Where(pair => pair.Value.GetProperty("isDefault").GetBoolean()).Select(pair => pair.Key));

        // The old default is now an ordinary offered rate and can be switched off.
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("18", isEnabled: false, isDefault: false)).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_non_payers_write_answers_not_subject_as_the_default_the_list_shows(bool hasRow)
    {
        // #1191: the answer used to repeat what was sent. With and without a stored row: the two paths that write one.
        if (hasRow)
        {
            Assert.Equal(HttpStatusCode.OK, (await PutAsync("np", isEnabled: true, isDefault: false)).StatusCode);
        }

        await RecordVatStatusAsync(daysAgo: 30, isVatPayer: false);

        var response = await PutAsync("np", isEnabled: true, isDefault: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(body.GetProperty("isDefault").GetBoolean());
        Assert.True(body.GetProperty("isEnabled").GetBoolean());
    }

    [Theory]
    [InlineData("{\"isEnabled\": false}", "/isDefault")]
    [InlineData("{\"isDefault\": false}", "/isEnabled")]
    [InlineData("{}", "/isEnabled")]
    public async Task A_missing_field_is_400_catalog_vat_setting_invalid_and_switches_nothing(string json, string field)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/catalog/vat-rates/zw")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_harness.Client));
        var response = await _harness.Client.SendAsync(request, Ct);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "catalog.vat_setting_invalid");
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM catalog.vat_rate_settings WHERE tenant_id = '{0}'"));
    }

    [Fact]
    public async Task Each_changed_row_leaves_one_audit_entry_a_default_move_two_and_a_put_that_changes_nothing_none()
    {
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("18", isEnabled: true, isDefault: true)).StatusCode);
        Assert.Equal(1, await AuditCountAsync());
        var created = Assert.Single(await StringsAsync(
            "SELECT action || '|' || (user_id IS NOT NULL)::text || '|' || changes::text FROM audit.entries WHERE tenant_id = '{0}' AND entity_type = 'VatRateSetting'"));
        Assert.StartsWith("Created|true|", created, StringComparison.Ordinal);

        // Moving the default changes two rows: the old default cleared and the new one created.
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("0", isEnabled: true, isDefault: true)).StatusCode);
        Assert.Equal(3, await AuditCountAsync());
        var cleared = Assert.Single(await StringsAsync(
            "SELECT changes::text FROM audit.entries WHERE tenant_id = '{0}' AND entity_type = 'VatRateSetting' AND action = 'Updated'"));
        using (var changes = JsonDocument.Parse(cleared))
        {
            var isDefault = changes.RootElement.EnumerateArray().Single(change => change.GetProperty("field").GetString() == "IsDefault");
            Assert.Equal("True", isDefault.GetProperty("old").GetString(), ignoreCase: true);
            Assert.Equal("False", isDefault.GetProperty("new").GetString(), ignoreCase: true);
        }

        // The same state again changes no row and leaves no entry.
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("0", isEnabled: true, isDefault: true)).StatusCode);
        Assert.Equal(3, await AuditCountAsync());
    }

    [Fact]
    public async Task A_new_product_with_a_switched_off_rate_is_refused_catalog_vat_rate_disabled()
    {
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("0", isEnabled: false, isDefault: false)).StatusCode);

        var response = await _harness.PostJsonAsync("/api/metadata/records/product", new { data = Product("P-OFF", "0") });

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "catalog.vat_rate_disabled");
        Assert.True(problem.GetProperty("errors").TryGetProperty("/vatRate", out _));
    }

    [Fact]
    public async Task An_old_product_that_carries_a_switched_off_rate_can_be_renamed()
    {
        var (id, version) = await CreateProductAsync("P-OLD", "0");
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("0", isEnabled: false, isDefault: false)).StatusCode);

        var renamed = await UpdateProductAsync(id, version, Product("P-OLD", "0", name: "Widget renamed"));

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(["Widget renamed|0"], await StringsAsync($"SELECT name || '|' || vat_rate_code FROM catalog.products WHERE id = '{id}'"));
    }

    [Fact]
    public async Task An_old_product_with_a_switched_off_rate_can_move_to_an_offered_rate()
    {
        var (id, version) = await CreateProductAsync("P-MOVE", "0");
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("0", isEnabled: false, isDefault: false)).StatusCode);

        var moved = await UpdateProductAsync(id, version, Product("P-MOVE", "18"));

        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal(["18"], await StringsAsync($"SELECT vat_rate_code FROM catalog.products WHERE id = '{id}'"));
    }

    [Fact]
    public async Task Another_product_cannot_be_changed_to_a_switched_off_rate()
    {
        var (id, version) = await CreateProductAsync("P-OTHER", "18");
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("0", isEnabled: false, isDefault: false)).StatusCode);

        var response = await UpdateProductAsync(id, version, Product("P-OTHER", "0"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "catalog.vat_rate_disabled");
        Assert.Equal(["18"], await StringsAsync($"SELECT vat_rate_code FROM catalog.products WHERE id = '{id}'"));
    }

    [Fact]
    public async Task A_new_non_payers_product_file_without_a_rate_loads_as_not_subject()
    {
        await RecordVatStatusAsync(daysAgo: 0, isVatPayer: false);

        var loaded = await LoadProductFileAsync("A-1", apply: true);

        Assert.Equal(["created"], loaded.Outcomes);
        Assert.Equal(["A-1|np"], await StringsAsync("SELECT code || '|' || vat_rate_code FROM catalog.products WHERE tenant_id = '{0}'"));
        Assert.Equal(["np"], await DefaultsAsync());
    }

    [Fact]
    public async Task An_existing_company_gets_not_subject_as_a_non_payer_and_an_empty_default_as_a_payer_again()
    {
        // The company chose 18 as a payer and switched "not subject" off, ten days ago.
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("18", isEnabled: true, isDefault: true)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("np", isEnabled: false, isDefault: false)).StatusCode);
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE catalog.vat_rate_settings SET updated_at = updated_at - interval '10 days' WHERE tenant_id = '{_tenant.Value}'",
                Ct);
        }

        Assert.Equal(["18"], await DefaultsAsync());

        await RecordVatStatusAsync(daysAgo: 5, isVatPayer: false);

        Assert.Equal(["np"], await DefaultsAsync());
        Assert.True((await RatesAsync())["np"].GetProperty("isEnabled").GetBoolean());
        Assert.Equal(["created"], (await LoadProductFileAsync("B-1", apply: true)).Outcomes);
        await CreateProductAsync("B-2", "np");
        Assert.Equal(
            ["B-1|np", "B-2|np"],
            await StringsAsync("SELECT code || '|' || vat_rate_code FROM catalog.products WHERE tenant_id = '{0}' ORDER BY code"));

        await RecordVatStatusAsync(daysAgo: 0, isVatPayer: true);

        Assert.Empty(await DefaultsAsync());
        var refused = await LoadProductFileAsync("B-3", apply: false);
        Assert.Equal(["vatRate:catalog.vat_rate_no_default"], refused.Errors(0));

        // Choosing the same rate again makes it the default again.
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("18", isEnabled: true, isDefault: true)).StatusCode);
        Assert.Equal(["18"], await DefaultsAsync());
    }

    [Fact]
    public async Task A_non_payer_cannot_move_its_default_409_catalog_vat_not_payer_or_switch_not_subject_off()
    {
        await RecordVatStatusAsync(daysAgo: 0, isVatPayer: false);

        await AssertProblemAsync(await PutAsync("18", isEnabled: true, isDefault: true), HttpStatusCode.Conflict, "catalog.vat_not_payer");
        await AssertProblemAsync(await PutAsync("np", isEnabled: false, isDefault: false), HttpStatusCode.Conflict, "catalog.vat_default_in_use");
        Assert.Equal(["np"], await DefaultsAsync());
    }

    [Fact]
    public async Task A_write_waits_for_the_companys_vat_settings_lock()
    {
        // A second session holds the company's lock in an open transaction. The PUT must wait on it (seen in pg_locks), and finish
        // only after the lock is released. The bound only stops a failing run; no sleep is part of the proof.
        await using var holder = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await using (var take = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@key))", holder, transaction))
        {
            take.Parameters.AddWithValue("key", "catalog.vat:" + _tenant.Value);
            await take.ExecuteNonQueryAsync(Ct);
        }

        var put = PutAsync("zw", isEnabled: false, isDefault: false);

        await WaitUntilAsync(
            $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND objsubid = 1 AND objid::bigint = (hashtext('catalog.vat:{_tenant.Value}')::bigint & 4294967295) AND {TestDatabase.InThisDatabase}",
            "the PUT never waited on the company's VAT settings lock",
            put);
        Assert.False(put.IsCompleted);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM catalog.vat_rate_settings WHERE tenant_id = '{0}'"));

        await transaction.CommitAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, (await put.WaitAsync(Bound, Ct)).StatusCode);
        Assert.Equal(["zw"], await StringsAsync("SELECT rate_code FROM catalog.vat_rate_settings WHERE tenant_id = '{0}'"));
    }

    [Fact]
    public async Task A_first_write_that_collides_with_another_on_the_unique_index_is_409_catalog_vat_rate_conflict()
    {
        // A writer that skips the lock inserts the same rate in an open transaction; the PUT's insert waits on the unique index and,
        // once the other writer commits, answers 409 instead of a 500.
        await using var other = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        await using var transaction = await other.BeginTransactionAsync(Ct);
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO catalog.vat_rate_settings (id, tenant_id, rate_code, is_enabled, is_default, created_at, updated_at)
            VALUES (@id, @tenant, 'zw', true, false, now(), now())
            """,
            other,
            transaction))
        {
            insert.Parameters.AddWithValue("id", Guid.CreateVersion7());
            insert.Parameters.AddWithValue("tenant", _tenant.Value);
            await insert.ExecuteNonQueryAsync(Ct);
        }

        var put = PutAsync("zw", isEnabled: false, isDefault: false);

        await WaitUntilAsync(
            // A transaction-id lock has no database in pg_locks; the waiting session's does.
            "SELECT count(*) FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid WHERE l.locktype = 'transactionid' AND NOT l.granted AND a.query LIKE '%vat_rate_settings%' AND a.datname = current_database()",
            "the PUT's insert never waited on the other writer's row",
            put);
        await transaction.CommitAsync(Ct);

        await AssertProblemAsync(await put.WaitAsync(Bound, Ct), HttpStatusCode.Conflict, "catalog.vat_rate_conflict");
        Assert.Equal(["zw|true"], await StringsAsync("SELECT rate_code || '|' || is_enabled::text FROM catalog.vat_rate_settings WHERE tenant_id = '{0}'"));
    }

    private Task<Answer> LoadProductFileAsync(string code, bool apply) =>
        ImportTestHost.ImportAsync(_harness.Client, "product", $"Kod,Ad\n{code},Kabel\n", apply);

    private async Task<string[]> DefaultsAsync() =>
        [.. (await RatesAsync()).Where(pair => pair.Value.GetProperty("isDefault").GetBoolean()).Select(pair => pair.Key)];

    /// <summary>Nothing records a status through the product yet, so the test writes the history row itself.</summary>
    private async Task RecordVatStatusAsync(int daysAgo, bool isVatPayer)
    {
        var from = CompanyTime.Today(_harness.Clock.UtcNow, "Asia/Baku").AddDays(-daysAgo);
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        await TestDatabase.ExecuteAsync(
            app,
            $"INSERT INTO sales.vat_statuses (id, tenant_id, effective_from, is_vat_payer, recorded_at, recorded_by) VALUES ('{Guid.CreateVersion7()}', '{_tenant.Value}', '{from:yyyy-MM-dd}', {(isVatPayer ? "true" : "false")}, now(), NULL)",
            Ct);
    }

    private Task<HttpResponseMessage> PutAsync(string code, bool isEnabled, bool isDefault) =>
        _harness.PutJsonAsync($"/api/catalog/vat-rates/{code}", new { isEnabled, isDefault });

    private async Task<Dictionary<string, JsonElement>> RatesAsync()
    {
        var rates = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/catalog/vat-rates", Ct);
        return rates.EnumerateArray().ToDictionary(rate => rate.GetProperty("code").GetString()!);
    }

    private static Dictionary<string, object?> Product(string code, string vatRate, string name = "Widget") =>
        new()
        {
            ["code"] = code,
            ["name"] = name,
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = vatRate,
            ["isActive"] = true,
        };

    private async Task<(Guid Id, int Version)> CreateProductAsync(string code, string vatRate)
    {
        var created = await _harness.PostJsonAsync("/api/metadata/records/product", new { data = Product(code, vatRate) });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return (body.GetProperty("id").GetGuid(), body.GetProperty("version").GetInt32());
    }

    private Task<HttpResponseMessage> UpdateProductAsync(Guid id, int version, Dictionary<string, object?> data) =>
        _harness.PutJsonAsync($"/api/metadata/records/product/{id}", new { version, data });

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"expected {(int)status} {code}, got {(int)response.StatusCode}: {text}");
        var problem = JsonDocument.Parse(text).RootElement.Clone();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private Task<long> AuditCountAsync() =>
        CountAsync("SELECT count(*) FROM audit.entries WHERE tenant_id = '{0}' AND entity_type = 'VatRateSetting'");

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, string.Format(System.Globalization.CultureInfo.InvariantCulture, sql, _tenant.Value), Ct);
    }

    private async Task<List<string>> StringsAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, string.Format(System.Globalization.CultureInfo.InvariantCulture, sql, _tenant.Value), Ct);
    }

    /// <summary>Polls a count until it is positive; fails when the bound passes or the request finished without ever waiting.</summary>
    private async Task WaitUntilAsync(string sql, string failure, Task request)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct =>
            {
                var count = await TestDatabase.CountAsync(owner, sql, ct);
                Assert.False(count == 0 && request.IsCompleted, $"{failure}: it finished first.");
                return count;
            },
            count => count > 0,
            failure,
            Ct,
            Bound);
    }
}
