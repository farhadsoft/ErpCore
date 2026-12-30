using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Catalog.Infrastructure;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The standard price types (GH #775): a company gets Cost, Sales and Wholesale at sign-up or at the next start, a list it already has under
/// a standard name is taken over with its id, and its own default is never moved. The host runs as <c>erpcore_app</c>, so row-level
/// security holds in every case. One host per class, companies of its own per Fact.
/// </summary>
public sealed class StandardPriceTypesTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private static readonly TimeSpan Bound = TestTimeouts.Scaled(TimeSpan.FromSeconds(30));

    private static readonly string[] Standard = ["Cost|cost|False", "Sales|sale|True", "Wholesale|wholesale|False"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StandardPriceTypesRunner Runner => host.Harness.Factory.Services.GetRequiredService<StandardPriceTypesRunner>();

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Sign_up_gives_a_company_its_three_types_with_one_audit_row_each_by_no_user()
    {
        var company = await SignUpAsync();

        Assert.Equal(Standard, await ListsAsync(company));
        Assert.Equal(["PLN"], await StringsAsync($"SELECT DISTINCT currency FROM catalog.price_lists WHERE tenant_id = '{company.Value}'"));
        Assert.Equal(
            ["Created|", "Created|", "Created|"],
            await StringsAsync($"SELECT action || '|' || coalesce(user_id::text, '') FROM audit.entries WHERE tenant_id = '{company.Value}' AND entity_type = 'PriceList'"));
    }

    [Theory]
    [InlineData("AZ", "AZN", "Maya|cost|False", "Satış|sale|True", "Topdan|wholesale|False")]
    [InlineData("PL", "PLN", "Cost|cost|False", "Sales|sale|True", "Wholesale|wholesale|False")]
    [InlineData("UA", "UAH", "Cost|cost|False", "Sales|sale|True", "Wholesale|wholesale|False")]
    [InlineData("DE", "EUR", "Cost|cost|False", "Sales|sale|True", "Wholesale|wholesale|False")]
    public async Task The_names_follow_the_language_of_the_companys_book(string country, string currency, params string[] expected)
    {
        var company = await SignUpAsync(country, currency);

        Assert.Equal(expected, await ListsAsync(company));
        Assert.Equal(expected[0].StartsWith("Maya", StringComparison.Ordinal), ChartProvisioner.Language(country) == "az");
    }

    [Fact]
    public async Task An_Azerbaijani_companys_own_list_with_an_English_name_is_not_taken_over()
    {
        var company = await SignUpAsync("AZ", "AZN");
        var own = new Row("Cost");
        await ReplaceListsAsync(company, own);

        await Runner.RunAsync(company, Ct);

        Assert.Equal(["Cost||False", "Maya|cost|False", "Satış|sale|True", "Topdan|wholesale|False"], await ListsAsync(company));
        Assert.DoesNotContain(own.Id, await KindIdsAsync(company, "cost"));
    }

    [Fact]
    public async Task Sign_up_while_signed_in_to_another_company_fills_the_new_one_and_leaves_the_caller_where_it_was()
    {
        var first = await SignUpAsync();
        var before = await IdsAsync(first);
        await using var scope = host.Harness.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.Current = first;

        var result = await scope.ServiceProvider.GetRequiredService<IAccountService>().SignUpAsync(
            new SignUpRequest("Second", "PL", "PLN", null, $"second-{Guid.NewGuid():N}@example.com", BffHarness.Password),
            new SignUpLinks(
                new Uri(BffHarness.PublicOrigin + "/Account/ConfirmEmail"),
                new Uri(BffHarness.PublicOrigin + "/Account/Login"),
                new Uri(BffHarness.PublicOrigin + "/Account/ForgotPassword")),
            Ct);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(Standard, await ListsAsync(result.Value));
        Assert.Equal(before, await IdsAsync(first));
        Assert.Equal(first, context.Current);
    }

    [Fact]
    public async Task A_sign_up_goes_on_when_the_price_types_fail_and_the_next_start_makes_them()
    {
        await ExecuteAsync(
            """
            CREATE FUNCTION public.refuse_price_list() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''refused by the test''; END';
            CREATE TRIGGER refuse_price_list BEFORE INSERT ON catalog.price_lists FOR EACH ROW EXECUTE FUNCTION public.refuse_price_list();
            """);
        TenantId company;
        try
        {
            company = await SignUpAsync();
        }
        finally
        {
            await ExecuteAsync("DROP TRIGGER refuse_price_list ON catalog.price_lists; DROP FUNCTION public.refuse_price_list();");
        }

        Assert.Empty(await ListsAsync(company));

        await StartUp().StartAsync(Ct);
        Assert.Equal(Standard, await ListsAsync(company));
    }

    [Fact]
    public async Task A_start_fills_every_company_and_one_that_fails_does_not_stop_the_next()
    {
        // The directory answers the oldest company first, so the one that fails comes before the other two.
        var failing = await SignUpAsync();
        var second = await SignUpAsync();
        var third = await SignUpAsync();
        foreach (var company in new[] { failing, second, third })
        {
            await ReplaceListsAsync(company);
        }

        await ExecuteAsync(
            $"""
            CREATE FUNCTION public.refuse_price_list() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''refused by the test''; END';
            CREATE TRIGGER refuse_price_list BEFORE INSERT ON catalog.price_lists FOR EACH ROW
                WHEN (NEW.tenant_id = '{failing.Value}') EXECUTE FUNCTION public.refuse_price_list();
            """);
        try
        {
            await StartUp().StartAsync(Ct);
        }
        finally
        {
            await ExecuteAsync("DROP TRIGGER refuse_price_list ON catalog.price_lists; DROP FUNCTION public.refuse_price_list();");
        }

        Assert.Empty(await ListsAsync(failing));
        Assert.Equal(Standard, await ListsAsync(second));
        Assert.Equal(Standard, await ListsAsync(third));

        // The next start repairs the one that failed.
        await StartUp().StartAsync(Ct);
        Assert.Equal(Standard, await ListsAsync(failing));
    }

    [Fact]
    public async Task A_second_run_changes_nothing()
    {
        var company = await SignUpAsync();
        var before = await IdsAsync(company);

        await Runner.RunAsync(company, Ct);

        Assert.Equal(before, await IdsAsync(company));
        Assert.Equal(3, await CountAsync($"SELECT count(*) FROM audit.entries WHERE tenant_id = '{company.Value}' AND entity_type = 'PriceList'"));
    }

    [Fact]
    public async Task The_lists_the_old_button_made_are_taken_over_with_their_ids()
    {
        var company = await SignUpAsync();
        // The names every company got before GH #1121, a Polish one too: they stay as stored, and only the missing list gets the new name.
        var sale = new Row("Satış", IsDefault: true);
        var wholesale = new Row("Topdan");
        await ReplaceListsAsync(company, sale, wholesale);

        await Runner.RunAsync(company, Ct);

        Assert.Equal(["Cost|cost|False", "Satış|sale|True", "Topdan|wholesale|False"], await ListsAsync(company));
        Assert.Equal([sale.Id], await KindIdsAsync(company, "sale"));
        Assert.Equal([wholesale.Id], await KindIdsAsync(company, "wholesale"));
    }

    [Fact]
    public async Task A_companys_own_default_stays_the_only_default()
    {
        var company = await SignUpAsync();
        var own = new Row("Pərakəndə", IsDefault: true);
        await ReplaceListsAsync(company, own);

        await Runner.RunAsync(company, Ct);

        Assert.Equal(["Cost|cost|False", "Pərakəndə||True", "Sales|sale|False", "Wholesale|wholesale|False"], await ListsAsync(company));
        Assert.Contains(own.Id, await IdsAsync(company));
    }

    [Fact]
    public async Task A_default_list_named_Maya_stays_an_ordinary_one_and_a_cost_list_is_added_beside_it()
    {
        var company = await SignUpAsync();
        var own = new Row("Cost", IsDefault: true);
        await ReplaceListsAsync(company, own);

        await Runner.RunAsync(company, Ct);

        Assert.Equal(["Cost||True", "Cost 2|cost|False", "Sales|sale|False", "Wholesale|wholesale|False"], await ListsAsync(company));
        Assert.DoesNotContain(own.Id, await KindIdsAsync(company, "cost"));
    }

    [Fact]
    public async Task A_new_standard_list_takes_the_first_free_number_when_another_list_has_its_name_in_any_letters()
    {
        var company = await SignUpAsync();
        await ReplaceListsAsync(company, new Row("cost"), new Row("Cost 2"), new Row("SALES", IsDefault: true));

        await Runner.RunAsync(company, Ct);

        Assert.Equal(
            ["Cost 2||False", "Cost 3|cost|False", "SALES||True", "Sales 2|sale|False", "Wholesale|wholesale|False", "cost||False"],
            await ListsAsync(company));
    }

    [Fact]
    public async Task Of_two_lists_with_a_standard_name_the_default_wins_and_else_the_oldest()
    {
        var company = await SignUpAsync();
        var olderSale = new Row("Sales", Day: 1);
        var defaultSale = new Row("Sales", IsDefault: true, Day: 2);
        // The older one has the later id (its time part is an hour ahead), so neither the insertion order nor the id can pick it.
        var newerWholesale = new Row("Wholesale", Day: 4);
        var olderWholesale = new Row("Wholesale", Day: 3) { Id = Guid.CreateVersion7(DateTimeOffset.UtcNow.AddHours(1)) };
        await ReplaceListsAsync(company, olderSale, defaultSale, newerWholesale, olderWholesale);

        await Runner.RunAsync(company, Ct);

        Assert.Equal([defaultSale.Id], await KindIdsAsync(company, "sale"));
        Assert.Equal([olderWholesale.Id], await KindIdsAsync(company, "wholesale"));
        Assert.Equal(5, (await ListsAsync(company)).Count);
    }

    [Fact]
    public async Task Two_runs_at_once_make_each_type_once()
    {
        var company = await SignUpAsync();
        await ReplaceListsAsync(company);

        // The test holds the company's lock until both runs wait on it: both have then seen a company without lists.
        await using var holder = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, company, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await using (var take = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@key))", holder, transaction))
        {
            take.Parameters.AddWithValue("key", StandardPriceTypes.LockPrefix + company.Value);
            await take.ExecuteNonQueryAsync(Ct);
        }

        var runs = new[] { Runner.RunAsync(company, Ct), Runner.RunAsync(company, Ct) };
        await WaitForTwoWaitersAsync(company, runs);
        await transaction.CommitAsync(Ct);
        await Task.WhenAll(runs).WaitAsync(Bound, Ct);

        Assert.Equal(Standard, await ListsAsync(company));
    }

    [Fact]
    public async Task A_default_list_made_by_hand_meanwhile_stays_the_default_and_the_run_still_ends()
    {
        var company = await SignUpAsync();
        await ReplaceListsAsync(company);
        await using var other = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, company, Ct);
        await using var transaction = await other.BeginTransactionAsync(Ct);
        await using (var insert = new NpgsqlCommand(Insert(company, new Row("Pərakəndə", IsDefault: true)), other, transaction))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        // The run does not see the uncommitted default, so its own waits on the unique index and is refused after the commit.
        var run = Runner.RunAsync(company, Ct);
        await UntilAsync(
            $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {other.ProcessID} = ANY(pg_blocking_pids(pid))",
            1,
            "the run never waited on the other default list",
            run);
        await transaction.CommitAsync(Ct);
        await run.WaitAsync(Bound, Ct);

        Assert.Equal(["Cost|cost|False", "Pərakəndə||True", "Sales|sale|False", "Wholesale|wholesale|False"], await ListsAsync(company));
    }

    [Fact]
    public async Task Another_companys_types_are_refused_before_anything_is_read()
    {
        var company = await SignUpAsync();
        var other = await SignUpAsync();
        await ReplaceListsAsync(other);
        await using var scope = host.Harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => scope.ServiceProvider.GetRequiredService<StandardPriceTypes>().EnsureAsync(other, Ct));

        Assert.Empty(await ListsAsync(other));
    }

    [Theory]
    [InlineData("UPDATE catalog.price_lists SET is_default = (standard_kind = 'cost') WHERE tenant_id = '{0}' AND standard_kind = 'cost'", "ck_price_lists_cost_not_default")]
    [InlineData("UPDATE catalog.price_lists SET standard_kind = 'retail' WHERE tenant_id = '{0}' AND standard_kind = 'sale'", "ck_price_lists_standard_kind")]
    [InlineData("INSERT INTO catalog.price_lists (id, tenant_id, name, is_default, currency, standard_kind, created_at, updated_at) VALUES (gen_random_uuid(), '{0}', 'Cost', false, 'PLN', 'cost', now(), now())", "ux_price_lists_tenant_standard_kind")]
    public async Task The_database_refuses_a_default_cost_list_an_unknown_kind_and_a_second_list_of_a_kind(string sql, string constraint)
    {
        var company = await SignUpAsync();

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(sql.Replace("{0}", company.Value.ToString(), StringComparison.Ordinal)));

        Assert.Equal(constraint, refused.ConstraintName);
    }

    private Task<TenantId> SignUpAsync(string country = "PL", string currency = "PLN") =>
        host.Harness.SignUpAsync($"standard-{Guid.NewGuid():N}@example.com", country: country, currency: currency);

    private StandardPriceTypesStartup StartUp() =>
        host.Harness.Factory.Services.GetServices<IHostedService>().OfType<StandardPriceTypesStartup>().Single();

    /// <summary>A price list as an older version of the application left it: with no standard kind.</summary>
    private sealed record Row(string Name, bool IsDefault = false, int Day = 1)
    {
        public Guid Id { get; init; } = Guid.CreateVersion7();
    }

    private static string Insert(TenantId company, Row row) =>
        $"INSERT INTO catalog.price_lists (id, tenant_id, name, is_default, currency, created_at, updated_at) VALUES ('{row.Id}', '{company.Value}', '{row.Name}', {row.IsDefault}, 'PLN', '2026-01-0{row.Day}', '2026-01-0{row.Day}');";

    /// <summary>Puts the company back to before this change: only these lists, none of them standard.</summary>
    private Task ReplaceListsAsync(TenantId company, params Row[] rows) =>
        ExecuteAsync($"DELETE FROM catalog.price_lists WHERE tenant_id = '{company.Value}'; {string.Concat(rows.Select(row => Insert(company, row)))}");

    /// <summary>Name, kind and default of every list, by name and then kind (none last).</summary>
    private Task<List<string>> ListsAsync(TenantId company) =>
        StringsAsync(
            $"SELECT name || '|' || coalesce(standard_kind, '') || '|' || CASE WHEN is_default THEN 'True' ELSE 'False' END FROM catalog.price_lists WHERE tenant_id = '{company.Value}' ORDER BY name COLLATE \"C\", standard_kind NULLS LAST");

    private async Task<List<Guid>> IdsAsync(TenantId company) =>
        [.. (await StringsAsync($"SELECT id FROM catalog.price_lists WHERE tenant_id = '{company.Value}' ORDER BY id")).Select(Guid.Parse)];

    private async Task<List<Guid>> KindIdsAsync(TenantId company, string kind) =>
        [.. (await StringsAsync($"SELECT id FROM catalog.price_lists WHERE tenant_id = '{company.Value}' AND standard_kind = '{kind}'")).Select(Guid.Parse)];

    private Task WaitForTwoWaitersAsync(TenantId company, Task[] runs) =>
        UntilAsync(
            $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND objsubid = 1 AND objid::bigint = (hashtext('{StandardPriceTypes.LockPrefix}{company.Value}')::bigint & 4294967295) AND {TestDatabase.InThisDatabase}",
            2,
            "the two runs never waited on the company's lock",
            runs);

    /// <summary>Asks until the count is reached; work that ends before that fails the test at once.</summary>
    private async Task UntilAsync(string sql, long expected, string failure, params Task[] work)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct =>
            {
                var count = await TestDatabase.CountAsync(owner, sql, ct);
                if (count < expected && work.FirstOrDefault(task => task.IsCompleted) is { } early)
                {
                    await early;
                    Assert.Fail($"{failure}: the work ended first");
                }

                return count;
            },
            count => count >= expected,
            failure,
            Ct,
            timeout: Bound,
            interval: TimeSpan.FromMilliseconds(20));
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    private async Task<List<string>> StringsAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }
}
