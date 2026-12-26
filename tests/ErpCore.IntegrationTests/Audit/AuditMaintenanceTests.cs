using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using ErpCore.SharedKernel;
using Npgsql;
using NpgsqlTypes;

namespace ErpCore.IntegrationTests.Audit;

/// <summary>
/// Retention and GDPR erasure of the audit trail: the three maintenance functions are the only path that changes or removes an
/// audit row. They run as the NOLOGIN role <c>erpcore_audit_maintainer</c>, which the owner-run script reaches through
/// <c>SECURITY DEFINER</c>; the runtime role cannot call them, an erasure stays inside its company, and the maintenance ledger
/// (<c>AuditErasure</c>, <c>AuditRetention</c>) can be neither erased nor purged. Each test owns its companies and its time window, so
/// the purges here never touch another test's rows.
/// </summary>
public sealed class AuditMaintenanceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Maintainer = "erpcore_audit_maintainer";
    private const string Reason = "erasure request 2026-12";
    private const string Erased = "[erased]";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_erasure_rewrites_matching_values_and_keeps_everything_else_of_the_row()
    {
        await using var owner = await OwnerAsync();
        var tenant = Guid.CreateVersion7();
        var row = await SeedEntryAsync(owner, tenant, "Party", Changes(
            ("Email", "Subject@Ex.com", "other@ex.com"),
            ("Note", null, "Call SUBJECT@EX.COM tomorrow"),
            ("subject@ex.com", "kept", "kept too")));
        var untouched = await SeedEntryAsync(owner, tenant, "Party", Changes(("Note", "nothing", "personal")));
        var rowBefore = await RowWithoutChangesAsync(owner, "audit.entries", row);
        var untouchedBefore = await RowAsync(owner, "audit.entries", untouched);

        var counts = await EraseAsync(owner, tenant, ["subject@ex.com"], Reason, dryRun: false);

        Assert.Equal(new Dictionary<string, long> { ["Party"] = 1 }, counts);
        await AssertChangesAsync(owner, "audit.entries", row, Changes(("Email", Erased, "other@ex.com"), ("Note", null, Erased), ("subject@ex.com", "kept", "kept too")));
        Assert.Equal(rowBefore, await RowWithoutChangesAsync(owner, "audit.entries", row));
        Assert.Equal(untouchedBefore, await RowAsync(owner, "audit.entries", untouched));
    }

    [Fact]
    public async Task An_erasure_for_one_company_leaves_the_same_value_of_another_company_untouched()
    {
        await using var owner = await OwnerAsync();
        var (companyA, companyB) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var changes = Changes(("Email", null, "shared.subject@ex.com"));
        var inA = await SeedEntryAsync(owner, companyA, "Party", changes);
        var inB = await SeedEntryAsync(owner, companyB, "Party", changes);
        var bBefore = await RowAsync(owner, "audit.entries", inB);

        await EraseAsync(owner, companyA, ["shared.subject@ex.com"], Reason, dryRun: false);

        await AssertChangesAsync(owner, "audit.entries", inA, Changes(("Email", null, Erased)));
        Assert.Equal(bBefore, await RowAsync(owner, "audit.entries", inB));
    }

    [Fact]
    public async Task An_erasure_is_recorded_once_without_the_erased_values()
    {
        await using var owner = await OwnerAsync();
        var tenant = Guid.CreateVersion7();
        const string identifier = "Ledger.Subject@Ex.com";
        await SeedEntryAsync(owner, tenant, "Party", Changes(("Email", null, identifier)));
        await SeedEntryAsync(owner, tenant, "AppUser", Changes(("Name", identifier.ToUpperInvariant(), "x")));

        await EraseAsync(owner, tenant, [identifier], Reason, dryRun: false);

        var ledger = await LedgerAsync(owner, "audit.entries", $"tenant_id = '{tenant}' AND entity_type = 'AuditErasure'");
        var (id, action, userId, json) = Assert.Single(ledger);
        Assert.Equal(7, id.Version);
        Assert.Equal("Erased", action);
        Assert.Null(userId);
        AssertNoIdentifier(json, identifier);

        var fields = ShapedFields(json);
        Assert.Equal("2", fields["rows"]);
        Assert.Equal(new Dictionary<string, long> { ["AppUser"] = 1, ["Party"] = 1 }, JsonSerializer.Deserialize<Dictionary<string, long>>(fields["byEntityType"]!));
        Assert.Equal(Reason, fields["reason"]);
        Assert.False(string.IsNullOrEmpty(fields["operator"]));
    }

    [Fact]
    public async Task A_dry_run_counts_per_entity_type_and_changes_nothing_and_a_bad_request_is_refused()
    {
        await using var owner = await OwnerAsync();
        var tenant = Guid.CreateVersion7();
        var party = await SeedEntryAsync(owner, tenant, "Party", Changes(("Email", null, "dry.subject@ex.com")));
        await SeedEntryAsync(owner, tenant, "Invoice", Changes(("BuyerEmail", null, "dry.subject@ex.com")));
        await SeedEntryAsync(owner, tenant, "Invoice", Changes(("Note", "to DRY.SUBJECT@EX.COM", null)));
        var before = await RowAsync(owner, "audit.entries", party);

        var counts = await EraseAsync(owner, tenant, ["dry.subject@ex.com"], reason: null, dryRun: true);

        Assert.Equal(new Dictionary<string, long> { ["Invoice"] = 2, ["Party"] = 1 }, counts);
        Assert.Equal(before, await RowAsync(owner, "audit.entries", party));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{tenant}' AND entity_type = 'AuditErasure'", Ct));

        await AssertRefusedAsync(() => EraseAsync(owner, tenant, ["a@b."], Reason, dryRun: true));
        await AssertRefusedAsync(() => EraseAsync(owner, tenant, ["dry.subject@ex.com"], reason: null, dryRun: false));
        await AssertRefusedAsync(() => EraseAsync(owner, tenant, ["dry.subject@ex.com"], "  ", dryRun: false));
        await AssertRefusedAsync(() => EraseAsync(owner, tenant, ["dry.subject@ex.com"], "request of DRY.Subject@EX.com", dryRun: false));
        await AssertRefusedAsync(() => EraseAsync(owner, tenant: null, ["dry.subject@ex.com"], Reason, dryRun: false));
        Assert.Equal(before, await RowAsync(owner, "audit.entries", party));
    }

    [Fact]
    public async Task A_value_matches_only_the_whole_identifier_in_any_case_and_with_its_special_characters_literal()
    {
        await using var owner = await OwnerAsync();
        var tenant = Guid.CreateVersion7();
        var longer = await SeedEntryAsync(owner, tenant, "Party", Changes(("Email", null, "joanna@x.pl")));
        var exact = await SeedEntryAsync(owner, tenant, "Party", Changes(("Email", null, "anna@x.pl")));
        var inText = await SeedEntryAsync(owner, tenant, "Party", Changes(("Note", "Mail from SUBJECT@EX.COM, see thread", null)));
        var lookalike = await SeedEntryAsync(owner, tenant, "Party", Changes(("Email", null, "aab@x.pl")));
        var special = await SeedEntryAsync(owner, tenant, "Party", Changes(("Email", null, "a+b@x.pl")));
        var cyrillic = await SeedEntryAsync(owner, tenant, "Party", Changes(("Email", null, "олена.шевченко@x.ua")));

        await EraseAsync(owner, tenant, ["anna@x.pl", "subject@ex.com", "a+b@x.pl", "ОЛЕНА.ШЕВЧЕНКО@X.UA"], Reason, dryRun: false);

        await AssertChangesAsync(owner, "audit.entries", longer, Changes(("Email", null, "joanna@x.pl")));
        await AssertChangesAsync(owner, "audit.entries", exact, Changes(("Email", null, Erased)));
        await AssertChangesAsync(owner, "audit.entries", inText, Changes(("Note", Erased, null)));
        await AssertChangesAsync(owner, "audit.entries", lookalike, Changes(("Email", null, "aab@x.pl")));
        await AssertChangesAsync(owner, "audit.entries", special, Changes(("Email", null, Erased)));
        await AssertChangesAsync(owner, "audit.entries", cyrillic, Changes(("Email", null, Erased)));
    }

    [Fact]
    public async Task A_global_erasure_rewrites_matching_global_rows_and_records_itself_there()
    {
        await using var owner = await OwnerAsync();
        var identifier = $"global.{Guid.NewGuid():N}@ex.com";
        var user = await SeedGlobalAsync(owner, "AppUser", Changes(("NormalizedEmail", null, identifier.ToUpperInvariant())), At(2026, 1), entityTenant: null);

        var counts = await EraseGlobalAsync(owner, [identifier], Reason, dryRun: false);

        Assert.Equal(new Dictionary<string, long> { ["AppUser"] = 1 }, counts);
        await AssertChangesAsync(owner, "audit.global_entries", user, Changes(("NormalizedEmail", null, Erased)));
        var ledger = await LedgerAsync(owner, "audit.global_entries", "entity_type = 'AuditErasure' ORDER BY occurred_at DESC LIMIT 1");
        AssertNoIdentifier(Assert.Single(ledger).Changes, identifier);
    }

    [Fact]
    public async Task A_purge_takes_only_rows_older_than_the_cutoff_in_every_company_batch_by_batch()
    {
        await using var owner = await OwnerAsync();
        var (companyA, companyB) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        Guid[] old =
        [
            await SeedEntryAsync(owner, companyA, "Party", Changes(("Name", null, "a")), At(1971, 1)),
            await SeedEntryAsync(owner, companyA, "Party", Changes(("Name", null, "b")), At(1971, 2)),
            await SeedEntryAsync(owner, companyB, "Party", Changes(("Name", null, "c")), At(1971, 1)),
        ];
        var oldGlobal = await SeedGlobalAsync(owner, "AppUser", Changes(("Name", null, "d")), At(1971, 1), entityTenant: null);
        var newer = await SeedEntryAsync(owner, companyB, "Party", Changes(("Name", null, "e")), At(1971, 6));
        var newerGlobal = await SeedGlobalAsync(owner, "AppUser", Changes(("Name", null, "f")), At(1971, 6), entityTenant: null);

        // Each table has its own period: a run for one table reports, and touches, that table alone.
        var globalOnly = await PurgeAsync(owner, At(1971, 3), "delete", batch: 1, table: "global_entries");
        Assert.Equal(["global_entries"], globalOnly.Keys.ToArray());
        Assert.Equal(1, await CountAsync(owner, "audit.entries", old[0]));

        var calls = 0;
        while ((await PurgeAsync(owner, At(1971, 3), "delete", batch: 1)).Values.Sum(result => result.Matched) > 0)
        {
            calls++;
        }

        Assert.True(calls >= old.Length, $"a batch of 1 took {calls} calls for {old.Length} rows");
        foreach (var id in old)
        {
            Assert.Equal(0, await CountAsync(owner, "audit.entries", id));
        }

        Assert.Equal(0, await CountAsync(owner, "audit.global_entries", oldGlobal));
        Assert.Equal(1, await CountAsync(owner, "audit.entries", newer));
        Assert.Equal(1, await CountAsync(owner, "audit.global_entries", newerGlobal));

        await AssertRefusedAsync(() => PurgeAsync(owner, DateTimeOffset.UtcNow.AddDays(1), "delete"));
        await AssertRefusedAsync(() => PurgeAsync(owner, At(1971, 3), "truncate"));
        await AssertRefusedAsync(() => PurgeAsync(owner, At(1971, 3), "delete", batch: 0));
        await AssertRefusedAsync(() => PurgeAsync(owner, At(1971, 3), "delete", reason: null));
        await AssertRefusedAsync(() => PurgeAsync(owner, At(1971, 3), "delete", table: "identity.users"));
    }

    [Fact]
    public async Task A_purge_in_blank_mode_keeps_the_skeleton_of_each_row()
    {
        await using var owner = await OwnerAsync();
        var (companyA, companyB) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        Guid[] rows =
        [
            await SeedEntryAsync(owner, companyA, "Party", Changes(("Name", null, "a")), At(1975, 1)),
            await SeedEntryAsync(owner, companyB, "Party", Changes(("Name", null, "b")), At(1975, 1)),
        ];
        var global = await SeedGlobalAsync(owner, "AppUser", Changes(("Name", null, "c")), At(1975, 1), entityTenant: null);
        var skeletons = new List<string>();
        foreach (var id in rows)
        {
            skeletons.Add(await RowWithoutChangesAsync(owner, "audit.entries", id));
        }

        var result = await PurgeAsync(owner, At(1975, 3), "blank");

        Assert.True(result["entries"].Matched >= rows.Length);
        for (var index = 0; index < rows.Length; index++)
        {
            Assert.Equal("[]", await ChangesAsync(owner, "audit.entries", rows[index]));
            Assert.Equal(skeletons[index], await RowWithoutChangesAsync(owner, "audit.entries", rows[index]));
        }

        Assert.Equal("[]", await ChangesAsync(owner, "audit.global_entries", global));
        Assert.Equal(0, (await PurgeAsync(owner, At(1975, 3), "blank", dryRun: true))["entries"].Matched);
    }

    [Fact]
    public async Task The_maintenance_ledger_survives_a_purge_and_no_role_can_change_or_forge_it()
    {
        await using var owner = await OwnerAsync();
        var tenant = Guid.CreateVersion7();
        const string identifier = "kept.ledger@ex.com";
        await SeedEntryAsync(owner, tenant, "Party", Changes(("Email", null, identifier)));
        await EraseAsync(owner, tenant, [identifier], Reason, dryRun: false);
        var erasure = Assert.Single(await LedgerAsync(owner, "audit.entries", $"tenant_id = '{tenant}' AND entity_type = 'AuditErasure'")).Id;

        // The cutoff lies after the erasure row and after the first purge's own row: both are older than now() of the next call.
        await PurgeAsync(owner, cutoff: null, "delete", tenant: tenant);
        await PurgeAsync(owner, cutoff: null, "delete", tenant: tenant);

        Assert.Equal(1, await CountAsync(owner, "audit.entries", erasure));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{tenant}' AND entity_type = 'Party'", Ct));
        var retention = await LedgerAsync(owner, "audit.global_entries", $"entity_tenant_id = '{tenant}' AND entity_type = 'AuditRetention'");
        Assert.Equal(2, retention.Count);
        AssertNoIdentifier(Assert.Single(await LedgerAsync(owner, "audit.entries", $"id = '{erasure}'")).Changes, identifier);
        foreach (var row in retention)
        {
            AssertNoIdentifier(row.Changes, identifier);
        }

        await using (var maintainer = await MaintainerAsync(tenant))
        {
            await AssertRestrictedAsync(maintainer, $"UPDATE audit.entries SET changes = '[]' WHERE id = '{erasure}'");
            await AssertRestrictedAsync(maintainer, $"DELETE FROM audit.entries WHERE id = '{erasure}'");
            await AssertRestrictedAsync(maintainer, $"DELETE FROM audit.global_entries WHERE id = '{retention[0].Id}'");
            await AssertRestrictedAsync(maintainer, $"UPDATE audit.global_entries SET changes = '[]' WHERE id = '{retention[0].Id}'");
        }

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, new TenantId(tenant), Ct);
        await AssertRestrictedAsync(
            app,
            $"""
             INSERT INTO audit.entries (id, tenant_id, entity_type, entity_id, action, changes, occurred_at)
             VALUES ('{Guid.CreateVersion7()}', '{tenant}', 'AuditErasure', 'forged', 'Erased', '[]', now())
             """);
    }

    [Fact]
    public async Task A_company_on_legal_hold_is_skipped_by_every_purge_until_it_is_released()
    {
        await using var owner = await OwnerAsync();
        var (held, other) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var heldEntry = await SeedEntryAsync(owner, held, "Party", Changes(("Name", null, "a")), At(1981, 1));
        var heldGlobal = await SeedGlobalAsync(owner, "Tenant", Changes(("Name", null, "b")), At(1981, 1), held);
        var otherEntry = await SeedEntryAsync(owner, other, "Party", Changes(("Name", null, "c")), At(1981, 1));
        var otherGlobal = await SeedGlobalAsync(owner, "Tenant", Changes(("Name", null, "d")), At(1981, 1), other);

        // The script's hold and release statements, run by a role that row-level security binds (FORCE RLS binds a table owner that
        // is no superuser the same way): they work only because each one publishes the company first.
        var writer = $"audit_hold_probe_{Guid.NewGuid():N}";
        await TestDatabase.ExecuteAsync(owner, $"""
            CREATE ROLE {writer} NOLOGIN NOSUPERUSER NOBYPASSRLS;
            GRANT USAGE ON SCHEMA audit TO {writer};
            GRANT SELECT, INSERT, DELETE ON audit.legal_holds TO {writer};
            """, Ct);
        try
        {
            await using var holder = await OwnerAsync();
            await TestDatabase.ExecuteAsync(holder, $"SET ROLE {writer}", Ct);
            var unpublished = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
                holder, $"INSERT INTO audit.legal_holds (tenant_id, reason) VALUES ('{held}', 'litigation')", Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, unpublished.SqlState);
            await HoldStatementAsync(holder, HoldSql, held, "litigation");

            var dryRun = await PurgeAsync(owner, At(1981, 3), "delete", dryRun: true, tenant: held);
            Assert.Equal((0L, 1L), dryRun["entries"]);
            Assert.Equal((0L, 1L), dryRun["global_entries"]);

            while ((await PurgeAsync(owner, At(1981, 3), "delete")).Values.Sum(result => result.Matched) > 0)
            {
            }

            Assert.Equal(1, await CountAsync(owner, "audit.entries", heldEntry));
            Assert.Equal(1, await CountAsync(owner, "audit.global_entries", heldGlobal));
            Assert.Equal(0, await CountAsync(owner, "audit.entries", otherEntry));
            Assert.Equal(0, await CountAsync(owner, "audit.global_entries", otherGlobal));

            await using (var maintainer = await MaintainerAsync(held))
            {
                var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
                    maintainer, $"INSERT INTO audit.legal_holds (tenant_id, reason) VALUES ('{other}', 'x')", Ct));
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
            }

            await HoldStatementAsync(holder, ReleaseSql, held, reason: null);
            await TestDatabase.ExecuteAsync(holder, "RESET ROLE", Ct);
            Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM audit.legal_holds WHERE tenant_id = '{held}'", Ct));
            await PurgeAsync(owner, At(1981, 3), "delete", tenant: held);
            Assert.Equal(0, await CountAsync(owner, "audit.entries", heldEntry));
            Assert.Equal(0, await CountAsync(owner, "audit.global_entries", heldGlobal));
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, $"DROP OWNED BY {writer}; DROP ROLE {writer};", Ct);
        }
    }

    [Fact]
    public async Task The_runtime_role_cannot_call_any_maintenance_function()
    {
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), Ct);
        string[] calls =
        [
            "SELECT * FROM audit.erase_subject(gen_random_uuid(), ARRAY['someone@ex.com'], 'r', true)",
            "SELECT * FROM audit.erase_global_subject(ARRAY['someone@ex.com'], 'r', true)",
            "SELECT * FROM audit.purge_before(now() - interval '1 day', 'delete', 'r', true)",
        ];
        foreach (var call in calls)
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, call, Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        // Trigger functions cannot be called; every other function in the schema is closed to the runtime role.
        await using var owner = await OwnerAsync();
        Assert.Empty(await TestDatabase.StringsAsync(
            owner,
            """
            SELECT p.oid::regprocedure::text FROM pg_proc p
            WHERE p.pronamespace = 'audit'::regnamespace AND p.prorettype <> 'trigger'::regtype
              AND has_function_privilege('erpcore_app', p.oid, 'EXECUTE')
            """,
            Ct));
    }

    [Fact]
    public async Task No_role_can_become_the_maintainer_and_it_cannot_log_in_or_bypass_row_level_security()
    {
        await using var owner = await OwnerAsync();
        Assert.Equal(0, await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM pg_auth_members WHERE roleid = '{Maintainer}'::regrole AND (set_option OR inherit_option)",
            Ct));
        Assert.Equal(
            ["False"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT rolcanlogin OR rolsuper OR rolbypassrls OR rolinherit FROM pg_roles WHERE rolname = '{Maintainer}'",
                Ct));
    }

    [Fact]
    public async Task Erasure_and_purge_never_touch_accounting_records()
    {
        // A company that sold to the subject, through the API: a numbered invoice, a payment, a credit note, a refund, the ledger entries the
        // handlers posted and the series that numbered them. Each step is tracked, so no posting lands between the two snapshots.
        await using var sales = new SalesHarness(postgres, "audit-accounting");
        await sales.InitializeAsync();
        var tenant = sales.Tenant.Value;
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var (email, name) = ($"buyer.{suffix}@ex.com", $"Olena Buyer {suffix}");
        var warehouse = await sales.CreateWarehouseAsync();
        var customer = await sales.CreateCustomerAsync(name, email: email);
        var product = await sales.CreateProductAsync();
        await sales.TrackedAsync(() => sales.ReceiveAsync(warehouse, product, 10m, 10.00m));
        var invoice = await sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        JsonElement posted = default;
        await sales.TrackedAsync(async () => posted = await sales.PostAndReadAsync(invoice));
        HttpResponseMessage? payment = null;
        await sales.TrackedAsync(async () => payment = await sales.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice, amount = "73.80", method = "bank", paymentDate = "2026-11-28" }));
        Assert.Equal(HttpStatusCode.Created, payment!.StatusCode);
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var draftNote = await sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, draftNote.StatusCode);
        var note = (await draftNote.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await sales.TrackedAsync(() => sales.PostAndReadAsync(note));
        HttpResponseMessage? refund = null;
        await sales.TrackedAsync(async () => refund = await BffHarness.PostJsonAsync(
            sales.Client,
            "/api/payments/refunds",
            new { invoiceId = invoice, amount = "10.00", method = "bank", refundDate = "2026-11-28" },
            new Dictionary<string, string> { ["Idempotency-Key"] = "erasure-refund" }));
        Assert.Equal(HttpStatusCode.Created, refund!.StatusCode);
        await sales.TrackedAsync(async () => await sales.CreatedExpenseAsync("2026-11-28", comment: "Printer paper"));
        await sales.MapAdvancesAsync();
        await sales.StopVatAsync(sales.Today);
        var order = await sales.AdvanceOrderAsync(customer, warehouse, product);
        await sales.TrackedAsync(() => sales.TakenAsync(order, "5.00"));
        await sales.UsedAsync(order, "1");

        await using var owner = await OwnerAsync();
        var before = await AccountingAsync(owner, tenant);
        Assert.All(AccountingTables, table => Assert.DoesNotMatch("^0 rows", before[table]));
        Assert.Contains($"FV/2026/0001 73.80 {email} {name}", before["documents"], StringComparison.Ordinal);
        Assert.Contains("KOR/2026/0001", before["documents"], StringComparison.Ordinal);
        Assert.Equal("1 paid 73.80", before["payments"]);
        Assert.True(await TrailRowsAsync(owner, tenant) > 0, "the company has no audit rows for the purge to take");

        string[] identifiers = [email, name];
        await EraseAsync(owner, tenant, identifiers, Reason, dryRun: false);
        await EraseGlobalAsync(owner, identifiers, Reason, dryRun: false);
        await PurgeAsync(owner, cutoff: null, "blank", tenant: tenant);
        await PurgeAsync(owner, cutoff: null, "delete", tenant: tenant);

        // The trail of the company is gone; its accounting records are byte for byte what they were.
        Assert.Equal(0, await TrailRowsAsync(owner, tenant));
        var after = await AccountingAsync(owner, tenant);
        Assert.All(before, record => Assert.Equal(record, new KeyValuePair<string, string>(record.Key, after[record.Key])));
    }

    private const string HoldSql = "INSERT INTO audit.legal_holds (tenant_id, reason) VALUES (@tenant, @reason)";

    private const string ReleaseSql = "DELETE FROM audit.legal_holds WHERE tenant_id = @tenant";

    /// <summary>What the script runs for <c>hold</c> and <c>release</c>: the company is published for that transaction first.</summary>
    private static async Task HoldStatementAsync(NpgsqlConnection connection, string sql, Guid tenant, string? reason)
    {
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var publish = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection, transaction))
        {
            publish.Parameters.AddWithValue("tenant", tenant.ToString());
            await publish.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.AddWithValue("tenant", tenant);
            if (reason is not null)
            {
                command.Parameters.AddWithValue("reason", reason);
            }

            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    /// <summary>The maintainer itself, reached the only way there is: a superuser's <c>SET ROLE</c>, with a company published.</summary>
    private async Task<NpgsqlConnection> MaintainerAsync(Guid tenant)
    {
        var connection = await OwnerAsync();
        await TestDatabase.ExecuteAsync(connection, $"SET ROLE {Maintainer}; SELECT set_config('app.tenant_id', '{tenant}', false);", Ct);
        return connection;
    }

    private static DateTimeOffset At(int year, int month) => new(year, month, 1, 0, 0, 0, TimeSpan.Zero);

    private static string Changes(params (string Field, string? Old, string? New)[] changes) =>
        JsonSerializer.Serialize(changes.Select(change => new { field = change.Field, old = change.Old, @new = change.New }));

    private static async Task<Guid> SeedEntryAsync(NpgsqlConnection owner, Guid tenant, string entityType, string changes, DateTimeOffset? occurredAt = null)
    {
        var id = Guid.CreateVersion7();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO audit.entries (id, tenant_id, entity_type, entity_id, action, changes, user_id, occurred_at, correlation_id)
            VALUES (@id, @tenant, @type, @entity, 'Updated', @changes, @user, @at, 'corr-1')
            """,
            owner);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("tenant", tenant);
        command.Parameters.AddWithValue("type", entityType);
        command.Parameters.AddWithValue("entity", Guid.NewGuid().ToString());
        command.Parameters.Add(new NpgsqlParameter("changes", NpgsqlDbType.Jsonb) { Value = changes });
        command.Parameters.AddWithValue("user", Guid.NewGuid());
        command.Parameters.AddWithValue("at", occurredAt ?? DateTimeOffset.UtcNow);
        await command.ExecuteNonQueryAsync(Ct);
        return id;
    }

    private static async Task<Guid> SeedGlobalAsync(NpgsqlConnection owner, string entityType, string changes, DateTimeOffset occurredAt, Guid? entityTenant)
    {
        var id = Guid.CreateVersion7();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO audit.global_entries (id, entity_type, entity_id, action, changes, user_id, entity_tenant_id, occurred_at, correlation_id)
            VALUES (@id, @type, @entity, 'Updated', @changes, NULL, @tenant, @at, 'corr-1')
            """,
            owner);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("type", entityType);
        command.Parameters.AddWithValue("entity", Guid.NewGuid().ToString());
        command.Parameters.Add(new NpgsqlParameter("changes", NpgsqlDbType.Jsonb) { Value = changes });
        command.Parameters.Add(new NpgsqlParameter("tenant", NpgsqlDbType.Uuid) { Value = (object?)entityTenant ?? DBNull.Value });
        command.Parameters.AddWithValue("at", occurredAt);
        await command.ExecuteNonQueryAsync(Ct);
        return id;
    }

    private static Task<Dictionary<string, long>> EraseAsync(NpgsqlConnection owner, Guid? tenant, string[] identifiers, string? reason, bool dryRun) =>
        CountsAsync(
            owner,
            "SELECT entity_type, matched FROM audit.erase_subject(@tenant, @identifiers, @reason, @dry)",
            new NpgsqlParameter("tenant", NpgsqlDbType.Uuid) { Value = (object?)tenant ?? DBNull.Value },
            new NpgsqlParameter("identifiers", identifiers),
            new NpgsqlParameter("reason", NpgsqlDbType.Text) { Value = (object?)reason ?? DBNull.Value },
            new NpgsqlParameter("dry", dryRun));

    private static Task<Dictionary<string, long>> EraseGlobalAsync(NpgsqlConnection owner, string[] identifiers, string reason, bool dryRun) =>
        CountsAsync(
            owner,
            "SELECT entity_type, matched FROM audit.erase_global_subject(@identifiers, @reason, @dry)",
            new NpgsqlParameter("identifiers", identifiers),
            new NpgsqlParameter("reason", reason),
            new NpgsqlParameter("dry", dryRun));

    private static async Task<Dictionary<string, long>> CountsAsync(NpgsqlConnection owner, string sql, params NpgsqlParameter[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, owner);
        command.Parameters.AddRange(parameters);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var counts = new Dictionary<string, long>();
        while (await reader.ReadAsync(Ct))
        {
            counts[reader.GetString(0)] = reader.GetInt64(1);
        }

        return counts;
    }

    /// <summary>Every accounting table of a company: posted documents, payments, refunds, expenses, money taken on orders and its use, the journal and the series that numbered them.</summary>
    private static readonly string[] AccountingTables =
    [
        "sales.invoices",
        "sales.invoice_lines",
        "payments.payments",
        "payments.refunds",
        "payments.money_out",
        "payments.order_advances",
        "payments.advance_applications",
        "ledger.journal_entries",
        "ledger.journal_lines",
        "numbering.number_series",
    ];

    /// <summary>
    /// The accounting records of one company, read as the owner: per table the row count and the md5 of every row (all columns, the
    /// buyer snapshot included) in id order, then the numbers, amounts and buyer of each document in words a failure can name.
    /// </summary>
    private static async Task<Dictionary<string, string>> AccountingAsync(NpgsqlConnection owner, Guid tenant)
    {
        var records = new Dictionary<string, string>();
        foreach (var table in AccountingTables)
        {
            records[table] = await TenantScalarAsync(
                owner,
                tenant,
                $"SELECT count(*) || ' rows, md5 ' || COALESCE(md5(string_agg(t::text, chr(10) ORDER BY t.id)), '-') FROM {table} t WHERE t.tenant_id = @tenant");
        }

        records["documents"] = await TenantScalarAsync(
            owner,
            tenant,
            "SELECT COALESCE(string_agg(concat_ws(' ', kind, number, gross_amount, buyer_email, buyer_name), '; ' ORDER BY number), '-') FROM sales.invoices WHERE tenant_id = @tenant");
        records["payments"] = await TenantScalarAsync(
            owner,
            tenant,
            "SELECT count(*) || ' paid ' || COALESCE(sum(amount), 0) FROM payments.payments WHERE tenant_id = @tenant");
        records["ledger"] = await TenantScalarAsync(
            owner,
            tenant,
            "SELECT count(*) || ' lines, debit ' || COALESCE(sum(debit), 0) || ', credit ' || COALESCE(sum(credit), 0) FROM ledger.journal_lines WHERE tenant_id = @tenant");
        records["series"] = await TenantScalarAsync(
            owner,
            tenant,
            "SELECT COALESCE(string_agg(concat_ws(' ', code, prefix, year, last_value), '; ' ORDER BY code, year), '-') FROM numbering.number_series WHERE tenant_id = @tenant");
        return records;
    }

    /// <summary>The company's audit rows other than the maintenance ledger.</summary>
    private static Task<long> TrailRowsAsync(NpgsqlConnection owner, Guid tenant) =>
        TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{tenant}' AND entity_type NOT IN ('AuditErasure', 'AuditRetention')",
            Ct);

    private static async Task<string> TenantScalarAsync(NpgsqlConnection owner, Guid tenant, string sql)
    {
        await using var command = new NpgsqlCommand(sql, owner);
        command.Parameters.AddWithValue("tenant", tenant);
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>One call of <c>audit.purge_before</c>; a null cutoff is the database's <c>now()</c>.</summary>
    private static async Task<Dictionary<string, (long Matched, long HeldTenants)>> PurgeAsync(
        NpgsqlConnection owner,
        DateTimeOffset? cutoff,
        string mode,
        bool dryRun = false,
        int batch = 10000,
        Guid? tenant = null,
        string? reason = "retention test",
        string? table = null)
    {
        await using var command = new NpgsqlCommand(
            "SELECT table_name, matched, held_tenants FROM audit.purge_before(COALESCE(@cutoff, now()), @mode, @reason, @dry, @batch, @tenant, 'run-1', @table)",
            owner);
        command.Parameters.Add(new NpgsqlParameter("cutoff", NpgsqlDbType.TimestampTz) { Value = (object?)cutoff ?? DBNull.Value });
        command.Parameters.AddWithValue("mode", mode);
        command.Parameters.Add(new NpgsqlParameter("reason", NpgsqlDbType.Text) { Value = (object?)reason ?? DBNull.Value });
        command.Parameters.AddWithValue("dry", dryRun);
        command.Parameters.AddWithValue("batch", batch);
        command.Parameters.Add(new NpgsqlParameter("tenant", NpgsqlDbType.Uuid) { Value = (object?)tenant ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("table", NpgsqlDbType.Text) { Value = (object?)table ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var result = new Dictionary<string, (long, long)>();
        while (await reader.ReadAsync(Ct))
        {
            result[reader.GetString(0)] = (reader.GetInt64(1), reader.GetInt64(2));
        }

        return result;
    }

    private static async Task<List<(Guid Id, string Action, Guid? UserId, string Changes)>> LedgerAsync(NpgsqlConnection owner, string table, string where)
    {
        await using var command = new NpgsqlCommand($"SELECT id, action, user_id, changes::text FROM {table} WHERE {where}", owner);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new List<(Guid, string, Guid?, string)>();
        while (await reader.ReadAsync(Ct))
        {
            rows.Add((reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetGuid(2), reader.GetString(3)));
        }

        return rows;
    }

    /// <summary>Every element is <c>{field, old, new}</c>, the shape the trail's reader expects; returns field → new.</summary>
    private static Dictionary<string, string?> ShapedFields(string json)
    {
        using var document = JsonDocument.Parse(json);
        var fields = new Dictionary<string, string?>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            Assert.Equal(["field", "new", "old"], element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
            fields[element.GetProperty("field").GetString()!] = element.GetProperty("new").GetString();
        }

        return fields;
    }

    private static void AssertNoIdentifier(string json, string identifier)
    {
        Assert.DoesNotContain(identifier.ToLowerInvariant(), json, StringComparison.Ordinal);
        Assert.DoesNotContain(identifier.ToUpperInvariant(), json, StringComparison.Ordinal);
        Assert.DoesNotContain(identifier, json, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Compares through jsonb, which normalises key order, spacing and escapes on both sides.</summary>
    private static async Task AssertChangesAsync(NpgsqlConnection owner, string table, Guid id, string expected)
    {
        await using var command = new NpgsqlCommand("SELECT @expected::jsonb::text", owner);
        command.Parameters.AddWithValue("expected", expected);
        Assert.Equal((string)(await command.ExecuteScalarAsync(Ct))!, await ChangesAsync(owner, table, id));
    }

    private static Task<string> ChangesAsync(NpgsqlConnection owner, string table, Guid id) =>
        SingleAsync(owner, $"SELECT changes::text FROM {table} WHERE id = '{id}'");

    private static Task<string> RowAsync(NpgsqlConnection owner, string table, Guid id) =>
        SingleAsync(owner, $"SELECT to_jsonb(e)::text FROM {table} e WHERE id = '{id}'");

    private static Task<string> RowWithoutChangesAsync(NpgsqlConnection owner, string table, Guid id) =>
        SingleAsync(owner, $"SELECT (to_jsonb(e) - 'changes')::text FROM {table} e WHERE id = '{id}'");

    private static async Task<string> SingleAsync(NpgsqlConnection owner, string sql) =>
        Assert.Single(await TestDatabase.StringsAsync(owner, sql, Ct));

    private static Task<long> CountAsync(NpgsqlConnection owner, string table, Guid id) =>
        TestDatabase.CountAsync(owner, $"SELECT count(*) FROM {table} WHERE id = '{id}'", Ct);

    private static async Task AssertRefusedAsync(Func<Task> call)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(call);
        Assert.Equal(PostgresErrorCodes.InvalidParameterValue, refused.SqlState);
    }

    private static async Task AssertRestrictedAsync(NpgsqlConnection connection, string sql)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(connection, sql, Ct));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
    }
}
