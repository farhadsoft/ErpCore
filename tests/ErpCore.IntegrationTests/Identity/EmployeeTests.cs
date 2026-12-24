using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// The company's employee list (decision 47): kept inside the company, never deleted, one record per user. The routes' permissions are
/// rows of <see cref="PermissionMatrixTests"/>; the grant to companies that already exist is in <see cref="PermissionGrantMigrationTests"/>.
/// </summary>
public sealed class EmployeeTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Path = "/api/identity/employees";

    private BffHarness _harness = null!;

    private TenantId _tenant;

    private string _admin = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        (_tenant, _admin) = await NewCompanyAsync();
        await _harness.LoginAsync(_admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Another_companys_employee_is_refused()
    {
        var employee = await CreateAsync(_harness.Client, new { name = "Aysel" });
        var (other, otherEmail) = await NewCompanyAsync();
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, otherEmail);

        var refused = await BffHarness.PutJsonAsync(browser, $"{Path}/{employee}", new { name = "Taken over", isActive = true });
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Empty((await browser.GetFromJsonAsync<JsonElement>(Path, Ct)).EnumerateArray());

        // The service filters by the company too; this is the database's own refusal, with no filter in the query.
        var sql = $"SELECT count(*) FROM identity.employees WHERE id = '{employee}'";
        await using var theirs = await AppAsync(other);
        Assert.Equal(0, await TestDatabase.CountAsync(theirs, sql, Ct));
        await using var own = await AppAsync(_tenant);
        Assert.Equal(1, await TestDatabase.CountAsync(own, sql, Ct));
    }

    [Fact]
    public async Task The_application_role_cannot_delete_an_employee()
    {
        var employee = await CreateAsync(_harness.Client, new { name = "Aysel" });
        await using var app = await AppAsync(_tenant);

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => TestDatabase.ExecuteAsync(app, $"DELETE FROM identity.employees WHERE id = '{employee}'", Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task A_linked_user_must_be_a_member_of_this_company()
    {
        var (_, otherEmail) = await NewCompanyAsync();
        var outsider = await UserIdAsync(otherEmail);
        var employee = await CreateAsync(_harness.Client, new { name = "Aysel" });

        var created = await BffHarness.PostJsonAsync(_harness.Client, Path, new { name = "Rauf", userId = outsider });
        await AssertRefusedAsync(created, HttpStatusCode.BadRequest, "identity.employee_user_not_member");

        var updated = await _harness.PutJsonAsync($"{Path}/{employee}", new { name = "Aysel", userId = outsider, isActive = true });
        await AssertRefusedAsync(updated, HttpStatusCode.BadRequest, "identity.employee_user_not_member");

        Assert.Equal(["Aysel:"], await RowsAsync());
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Accountant")]
    [InlineData("Sales")]
    [InlineData("Warehouse")]
    public async Task A_posting_role_reads_the_list(string role)
    {
        await CreateAsync(_harness.Client, new { name = "Aysel" });
        var browser = await MemberAsync(role);

        var response = await browser.GetAsync(Path, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Aysel", Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task The_admin_keeps_the_list_and_a_name_or_a_warehouse_that_is_wrong_is_refused()
    {
        var shop = await CreateWarehouseAsync(_harness.Client);
        var employee = await CreateAsync(_harness.Client, new { name = "  Aysel  ", warehouseId = shop });

        var blank = await BffHarness.PostJsonAsync(_harness.Client, Path, new { name = "   " });
        await AssertRefusedAsync(blank, HttpStatusCode.BadRequest, "identity.employee_name_invalid");
        var tooLong = await BffHarness.PostJsonAsync(_harness.Client, Path, new { name = new string('a', 101) });
        await AssertRefusedAsync(tooLong, HttpStatusCode.BadRequest, "identity.employee_name_invalid");
        var unknown = await BffHarness.PostJsonAsync(_harness.Client, Path, new { name = "Rauf", warehouseId = Guid.NewGuid() });
        await AssertRefusedAsync(unknown, HttpStatusCode.BadRequest, "identity.employee_warehouse_unknown");

        var updated = await _harness.PutJsonAsync($"{Path}/{employee}", new { name = "Aysel M.", isActive = false });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var row = Assert.Single((await _harness.Client.GetFromJsonAsync<JsonElement>(Path, Ct)).EnumerateArray());
        Assert.Equal("Aysel M.", row.GetProperty("name").GetString());
        Assert.False(row.GetProperty("isActive").GetBoolean());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("warehouseId").ValueKind);
    }

    [Fact]
    public async Task A_member_names_only_themselves_and_only_once()
    {
        var browser = await MemberAsync("Sales");
        var (email, userId) = await UserOfAsync(browser);

        var own = await BffHarness.PostJsonAsync(browser, $"{Path}/own", new { name = "Rauf" });
        Assert.Equal(HttpStatusCode.Created, own.StatusCode);
        Assert.Equal(userId, (await own.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("userId").GetGuid());

        var again = await BffHarness.PostJsonAsync(browser, $"{Path}/own", new { name = "Rauf again" });
        await AssertRefusedAsync(again, HttpStatusCode.Conflict, "identity.employee_exists");

        // A second record of the same user from the list screen: no check in the code, the unique index alone refuses it.
        var second = await BffHarness.PostJsonAsync(_harness.Client, Path, new { name = "Rauf two", userId });
        await AssertRefusedAsync(second, HttpStatusCode.Conflict, "identity.employee_user_taken");

        Assert.Equal([$"Rauf:{email}"], await RowsAsync());
    }

    [Fact]
    public async Task The_first_use_makes_one_record_named_after_the_email()
    {
        var userId = await UserIdAsync(_admin);

        var first = await GetOrCreateAsync(userId);
        var second = await GetOrCreateAsync(userId);

        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.Equal(_admin.Split('@')[0], first.Value.Name);
        Assert.Equal(first.Value, second.Value);
        Assert.Equal([$"{first.Value.Name}:{_admin}"], await RowsAsync());
    }

    [Fact]
    public async Task A_first_use_that_loses_the_race_for_the_own_record_takes_the_winners()
    {
        var userId = await UserIdAsync(_admin);
        await using var other = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await other.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(
            other,
            $"INSERT INTO identity.employees (id, tenant_id, name, user_id, is_active) VALUES ('{Guid.CreateVersion7()}', '{_tenant.Value}', 'Winner', '{userId}', true)",
            Ct);
        var holder = (int)await TestDatabase.CountAsync(other, "SELECT pg_backend_pid()::bigint", Ct);

        // It does not see the uncommitted record, so it inserts, and waits for the other request on the unique index.
        var running = Task.Run(() => GetOrCreateAsync(userId), Ct);
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct => running.IsCompleted
                ? throw new InvalidOperationException("The first use finished without waiting for the other record.")
                : await TestDatabase.CountAsync(
                    watcher,
                    $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {holder} = ANY(pg_blocking_pids(pid))",
                    ct),
            waiting => waiting >= 1,
            "the insert waiting on the other record",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)),
            describe: waiting => $"waiting backends={waiting}");
        await transaction.CommitAsync(Ct);

        var own = await running;

        Assert.True(own.IsSuccess, own.Error?.Message);
        Assert.Equal("Winner", own.Value.Name);
        Assert.Equal([$"Winner:{_admin}"], await RowsAsync());
    }

    [Fact]
    public async Task An_inactive_own_record_is_refused_and_nothing_is_written()
    {
        var userId = await UserIdAsync(_admin);
        await CreateAsync(_harness.Client, new { name = "Gone", userId, isActive = false });
        var audited = await AuditRowsAsync();

        var own = await GetOrCreateAsync(userId);

        Assert.Equal("identity.employee_inactive", own.Error?.Code);
        Assert.Contains("Gone", own.Error!.Message, StringComparison.Ordinal);
        Assert.Equal([$"Gone:{_admin}"], await RowsAsync());
        Assert.Equal(audited, await AuditRowsAsync());
    }

    [Fact]
    public async Task The_audit_trail_does_not_hold_the_name()
    {
        var employee = await CreateAsync(_harness.Client, new { name = "Aysel Mammadova" });
        Assert.Equal(HttpStatusCode.OK, (await _harness.PutJsonAsync($"{Path}/{employee}", new { name = "Aysel Aliyeva", isActive = true })).StatusCode);

        var trail = await AuditRowsAsync();

        Assert.Equal(2, trail.Count);
        Assert.All(trail, changes => Assert.Contains("[personal]", changes, StringComparison.Ordinal));
        Assert.DoesNotContain(trail, changes => changes.Contains("Aysel", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_change_without_isActive_is_refused_and_keeps_the_record_inactive_and_linked()
    {
        var userId = await UserIdAsync(_admin);
        var employee = await CreateAsync(_harness.Client, new { name = "Gone", userId, isActive = false });

        var refused = await _harness.PutJsonAsync($"{Path}/{employee}", new { name = "Back" });

        await AssertRefusedAsync(refused, HttpStatusCode.BadRequest, "identity.employee_active_required");
        Assert.Equal([$"Gone:{_admin}"], await RowsAsync());
        var row = Assert.Single((await _harness.Client.GetFromJsonAsync<JsonElement>(Path, Ct)).EnumerateArray());
        Assert.False(row.GetProperty("isActive").GetBoolean());
    }

    /// <summary>The names are written escaped, so that no invisible or control character stands in this file.</summary>
    [Theory]
    [InlineData(@"a\u0000b")]
    [InlineData(@"a\u0007b")]
    [InlineData(@"\u202Eabc")]
    [InlineData(@"Ay\u200Bsel")]
    [InlineData(@"\u200B")]
    [InlineData(@"\u0301")]
    public async Task A_name_with_a_control_or_hidden_character_or_with_nothing_visible_is_refused(string escaped)
    {
        var name = Regex.Unescape(escaped);
        var employee = await CreateAsync(_harness.Client, new { name = "Aysel" });

        var created = await BffHarness.PostJsonAsync(_harness.Client, Path, new { name });
        await AssertRefusedAsync(created, HttpStatusCode.BadRequest, "identity.employee_name_invalid");
        var updated = await _harness.PutJsonAsync($"{Path}/{employee}", new { name, isActive = true });
        await AssertRefusedAsync(updated, HttpStatusCode.BadRequest, "identity.employee_name_invalid");

        Assert.Equal(["Aysel:"], await RowsAsync());
    }

    [Fact]
    public async Task An_Azerbaijani_name_is_kept_as_it_is_written()
    {
        const string name = "Əli İsmayılov-Qızı O'Neil 2";

        await CreateAsync(_harness.Client, new { name });

        Assert.Equal([$"{name}:"], await RowsAsync());
    }

    [Fact]
    public async Task A_module_finds_its_own_employee_active_or_not_and_no_other_companys()
    {
        var active = await CreateAsync(_harness.Client, new { name = "Aysel" });
        var inactive = await CreateAsync(_harness.Client, new { name = "Gone", isActive = false });
        var (_, otherEmail) = await NewCompanyAsync();
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, otherEmail);
        var theirs = await CreateAsync(browser, new { name = "Theirs" });

        Assert.Equal(new EmployeeSummary(active, "Aysel", true), await FindAsync(active));
        Assert.Equal(new EmployeeSummary(inactive, "Gone", false), await FindAsync(inactive));
        Assert.Null(await FindAsync(theirs));
    }

    [Fact]
    public async Task Another_companys_warehouse_is_refused_on_a_new_and_on_a_changed_employee()
    {
        var (_, otherEmail) = await NewCompanyAsync();
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, otherEmail);
        var theirs = await CreateWarehouseAsync(browser);
        var employee = await CreateAsync(_harness.Client, new { name = "Aysel" });

        var created = await BffHarness.PostJsonAsync(_harness.Client, Path, new { name = "Rauf", warehouseId = theirs });
        await AssertRefusedAsync(created, HttpStatusCode.BadRequest, "identity.employee_warehouse_unknown");
        var updated = await _harness.PutJsonAsync($"{Path}/{employee}", new { name = "Aysel", warehouseId = theirs, isActive = true });
        await AssertRefusedAsync(updated, HttpStatusCode.BadRequest, "identity.employee_warehouse_unknown");

        Assert.Equal(["Aysel:"], await RowsAsync());
    }

    /// <summary>A row written for another company is refused on insert by <c>TenantTablesTests</c>; this is the change of one.</summary>
    [Fact]
    public async Task The_application_role_cannot_move_an_employee_to_another_company()
    {
        var employee = await CreateAsync(_harness.Client, new { name = "Aysel" });
        var (other, _) = await NewCompanyAsync();
        await using var app = await AppAsync(_tenant);

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => TestDatabase.ExecuteAsync(app, $"UPDATE identity.employees SET tenant_id = '{other.Value}' WHERE id = '{employee}'", Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        Assert.Contains("row-level security", refused.MessageText, StringComparison.Ordinal);
    }

    private async Task<(TenantId Tenant, string Email)> NewCompanyAsync()
    {
        var email = $"emp-{Guid.NewGuid():N}@example.com";
        var tenant = await _harness.SignUpAsync(email, "Acme");
        await _harness.ConfirmAsync(email);
        return (tenant, email);
    }

    /// <summary>A second browser, signed in as a new member of the first company who holds the one role.</summary>
    private async Task<HttpClient> MemberAsync(string role)
    {
        var email = $"member-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(email, [role])).StatusCode);
        var browser = _harness.NewBrowser();
        await _harness.AcceptInvitationAsync(browser, email);
        browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private async Task<(string Email, Guid UserId)> UserOfAsync(HttpClient browser)
    {
        var email = (await browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct)).GetProperty("email").GetString()!;
        return (email, await UserIdAsync(email));
    }

    private static async Task<Guid> CreateAsync(HttpClient browser, object body)
    {
        var response = await BffHarness.PostJsonAsync(browser, Path, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateWarehouseAsync(HttpClient browser)
    {
        var response = await BffHarness.PostJsonAsync(browser, "/api/inventory/warehouses", new { code = "MAIN", name = "Main", isActive = true });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>The lookup a document module will make, in the first company.</summary>
    private async Task<EmployeeSummary?> FindAsync(Guid employee)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _tenant;
        return await scope.ServiceProvider.GetRequiredService<IEmployeeDirectory>().FindAsync(employee, Ct);
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    /// <summary>The first use of a document form, as a module will call it: in the company, as the user.</summary>
    private async Task<Result<EmployeeSummary>> GetOrCreateAsync(Guid userId)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.Current = _tenant;
        context.UserId = userId;
        return await scope.ServiceProvider.GetRequiredService<IEmployeeDirectory>().GetOrCreateOwnAsync(Ct);
    }

    private async Task<NpgsqlConnection> AppAsync(TenantId tenant) =>
        await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);

    private async Task<Guid> UserIdAsync(string email)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var ids = await TestDatabase.StringsAsync(owner, $"SELECT id::text FROM identity.\"AspNetUsers\" WHERE email = '{email}'", Ct);
        return Guid.Parse(Assert.Single(ids));
    }

    /// <summary>The first company's records, each as its name and the email of its login.</summary>
    private async Task<List<string>> RowsAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT e.name || ':' || coalesce(u.email, '') FROM identity.employees e LEFT JOIN identity.\"AspNetUsers\" u ON u.id = e.user_id WHERE e.tenant_id = '{_tenant.Value}' ORDER BY e.name",
            Ct);
    }

    private async Task<List<string>> AuditRowsAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{_tenant.Value}' AND entity_type ILIKE '%employee%'",
            Ct);
    }
}
