using System.Diagnostics;
using System.Globalization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Numbering.Application;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.Modules.Numbering.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Numbering;

/// <summary>
/// Catalog code series (GH #771, PR 1). No module calls the service yet, so the Facts play the owning module: <see cref="TypedCodes"/>
/// answers the two callbacks as the contract describes them. Every Fact counts in a company of its own, as the role the API uses.
/// </summary>
public sealed class CodeSeriesServiceTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Product = "PRODUCT";

    private static readonly SeriesFormat Default = new("P-", 5, YearPart: false, StartValue: 1, Enabled: true, Version: 0);

    private static readonly DateOnly Day = new(2026, 12, 22);

    private readonly TenantId _tenant = TenantId.New();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task CodesCountFromOne()
    {
        Assert.Equal("P-00001", await SavedAsync());
        Assert.Equal("P-00002", await SavedAsync());

        // Another catalog has its own count.
        Assert.Equal("A-001", await SavedAsync(format: Default with { Prefix = "A-", Digits = 3 }, series: "WAREHOUSE"));
    }

    [Fact]
    public async Task ConcurrentSavesGetEveryNumberOnce()
    {
        var codes = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => SavedAsync()));

        Assert.Equal(Enumerable.Range(1, 20).Select(Code), codes.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ARolledBackSaveBurnsNoNumber()
    {
        Assert.Equal("P-00001", await SavedAsync());
        await using (var save = await OpenAsync())
        {
            Assert.Equal("P-00002", (await save.AssignAsync(Default)).Value);
            await save.Transaction.RollbackAsync(Ct);
        }

        Assert.Equal("P-00002", await SavedAsync());
    }

    [Fact]
    public async Task AYearPartCountsEachYearApart()
    {
        var yearly = Default with { Prefix = "MAL-", YearPart = true };

        Assert.Equal("MAL-2026-00001", await SavedAsync(yearly));
        Assert.Equal("MAL-2026-00002", await SavedAsync(yearly));
        Assert.Equal("MAL-2027-00001", await SavedAsync(yearly, day: new DateOnly(2027, 1, 1)));

        // Without the year part the count is the company's one count, whatever the day.
        Assert.Equal("P-00001", await SavedAsync());
        Assert.Equal("P-00002", await SavedAsync(day: new DateOnly(2027, 1, 1)));
        Assert.Equal(["0:2", "2026:2", "2027:1"], await CountersAsync());
    }

    [Fact]
    public async Task RaisedStartValueJumpsTheCounter()
    {
        Assert.Equal("P-00001", await SavedAsync());
        Assert.Equal("P-01000", await SavedAsync(Default with { StartValue = 1000 }));

        // A lower start gives no number a second time.
        Assert.Equal("P-01001", await SavedAsync(Default with { StartValue = 5 }));
    }

    [Fact]
    public async Task ANewPrefixContinuesTheCount()
    {
        Assert.Equal("P-00001", await SavedAsync());
        Assert.Equal("MAL-00002", await SavedAsync(Default with { Prefix = "MAL-" }));
    }

    [Fact]
    public async Task PreviewWritesNothing()
    {
        // Before the first code there is no counter, and a preview does not make one.
        Assert.Equal("P-00001", await PreviewAsync());
        Assert.Equal("P-00001", await PreviewAsync());
        Assert.Empty(await CountersAsync());

        Assert.Equal("P-00001", await SavedAsync());
        Assert.Equal("P-00002", await PreviewAsync());
        Assert.Equal("P-00002", await PreviewAsync());
        Assert.Equal(["0:1"], await CountersAsync());
    }

    [Fact]
    public async Task PreviewMatchesNextSaveWith500TypedCodes()
    {
        var typed = new TypedCodes(Enumerable.Range(1, 500).Select(Code));

        Assert.Equal("P-00501", await PreviewAsync(typed));
        Assert.Equal("P-00501", await SavedAsync(typed: typed));
    }

    [Theory]
    [InlineData(5, "P-00006", "P-00010")]
    [InlineData(5, "P-00011", "P-00006", "P-00010")]
    [InlineData(5, "P-00007", "P-00006")]
    [InlineData(12, "P-00013", "P-00010")]
    public async Task PreviewTakesTheStepsOfTheSaveOnceThereIsACounter(int last, string next, params string[] typedCodes)
    {
        Assert.Equal(Code(last), await SavedAsync(Default with { StartValue = last }));
        var typed = new TypedCodes(typedCodes);

        // A typed code further on does not move the count until the count reaches it.
        Assert.Equal(next, await PreviewAsync(typed));
        Assert.Equal(next, await SavedAsync(typed: typed));
    }

    [Fact]
    public async Task PreviewFollowsARaisedStartValue()
    {
        Assert.Equal("P-00001", await SavedAsync());
        var raised = Default with { StartValue = 1000 };

        Assert.Equal("P-01000", await PreviewAsync(format: raised));
        Assert.Equal("P-01000", await SavedAsync(raised));
    }

    [Fact]
    public async Task ANewCounterStartsAfterTheHighestTypedCode()
    {
        var typed = new TypedCodes(["P-00500"]);

        Assert.Equal("P-00501", await PreviewAsync(typed));
        Assert.Equal("P-00501", await SavedAsync(typed: typed));
    }

    [Fact]
    public async Task ATypedCodeIsSkipped()
    {
        Assert.Equal("P-00001", await SavedAsync());

        Assert.Equal("P-00003", await SavedAsync(typed: new TypedCodes(["P-00002"])));
    }

    [Fact]
    public async Task LaterTypedBatchIsSkippedInOneStep()
    {
        Assert.Equal("P-00050", await SavedAsync(Default with { StartValue = 50 }));

        // A hundred typed codes against five tries: only the jump past all of them finds the next one.
        var typed = new TypedCodes(Enumerable.Range(51, 100).Select(Code));
        Assert.Equal("P-00151", await SavedAsync(typed: typed, tries: 5));
    }

    [Fact]
    public async Task YearPartTypedCodesSeedTheCounter()
    {
        var yearly = Default with { Prefix = "MAL-", YearPart = true };
        var typed = new TypedCodes([.. Enumerable.Range(1, 30).Select(number => $"MAL-2026-{number:D5}"), "MAL-2025-00099"]);

        Assert.Equal("MAL-2026-00031", await SavedAsync(yearly, typed));
    }

    [Fact]
    public async Task TypedCodesWiderThanDigitsExhaustTheSeries()
    {
        var typed = new TypedCodes(Enumerable.Range(100_000, 21).Select(Code));
        await using (var save = await OpenAsync())
        {
            // The preview first: it reads the counter that the save then creates in this transaction.
            Assert.Equal(
                "catalog.code_series_exhausted",
                (await save.Service().PreviewAsync(Product, Default, Day, typed.HighestAsync, typed.IsTakenAsync, Ct)).Error?.Code);
            var refused = await save.AssignAsync(Default, typed);
            Assert.Equal("catalog.code_series_exhausted", refused.Error?.Code);
        }

        // The way out the message names: more digits.
        Assert.Equal("P-100021", await SavedAsync(Default with { Digits = 6 }, typed));
    }

    [Fact]
    public async Task DisabledRuleRefusesEmptyKod()
    {
        var off = Default with { Enabled = false };
        await using var save = await OpenAsync();

        Assert.Equal("numbering.code_series_disabled", (await save.AssignAsync(off)).Error?.Code);
        Assert.Equal("numbering.code_series_disabled", (await save.Service().PreviewAsync(Product, off, Day, TypedCodes.None.HighestAsync, TypedCodes.None.IsTakenAsync, Ct)).Error?.Code);
    }

    [Fact]
    public async Task TwoTenantsCountApart()
    {
        var other = TenantId.New();
        Assert.True((await SetAsync(Default with { Prefix = "AA-" }, expectedVersion: 0)).IsSuccess);

        Assert.Equal("AA-00001", await SavedAsync());
        Assert.Equal("AA-00002", await SavedAsync());

        // The other company sees neither the saved format nor the count, and moves neither.
        Assert.Equal("P-00001", await SavedAsync(tenant: other));
        Assert.Equal("AA-00003", await SavedAsync());
    }

    [Fact]
    public async Task ASavedFormatReplacesTheDefault()
    {
        Assert.Equal(Default, await FormatAsync());

        var saved = await SetAsync(new SeriesFormat("MAL-", 4, YearPart: true, StartValue: 10, Enabled: true, Version: 99), expectedVersion: 0);

        var expected = new SeriesFormat("MAL-", 4, YearPart: true, StartValue: 10, Enabled: true, Version: 1);
        Assert.Equal(expected, saved.Value);
        Assert.Equal(expected, await FormatAsync());
        Assert.Equal("MAL-2026-0010", await PreviewAsync());
        Assert.Equal("MAL-2026-0010", await SavedAsync());
    }

    [Fact]
    public async Task StaleRuleVersionIsRefused()
    {
        Assert.Equal(1, (await SetAsync(Default, expectedVersion: 0)).Value.Version);
        Assert.Equal(2, (await SetAsync(Default with { Prefix = "B-" }, expectedVersion: 1)).Value.Version);

        // The first save again, and a change of a version that is gone.
        foreach (var version in new[] { 0, 1 })
        {
            Assert.Equal("numbering.format_stale", (await SetAsync(Default with { Prefix = "C-" }, version)).Error?.Code);
        }

        Assert.Equal("B-", (await FormatAsync()).Prefix);
    }

    [Fact]
    public async Task RuleChangeIsAudited()
    {
        Assert.True((await SetAsync(Default with { Prefix = "OLD-" }, expectedVersion: 0)).IsSuccess);
        Assert.True((await SetAsync(Default with { Prefix = "NEW-" }, expectedVersion: 1)).IsSuccess);
        Assert.True((await SetAsync(Default with { Prefix = "LATE-" }, expectedVersion: 1)).IsFailure);

        await using var owner = await OwnerAsync();
        var entries = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{_tenant.Value}' AND entity_type = 'SeriesFormat' ORDER BY id",
            Ct);
        Assert.Equal(2, entries.Count);
        Assert.Contains("OLD-", entries[0], StringComparison.Ordinal);
        Assert.Contains("OLD-", entries[1], StringComparison.Ordinal);
        Assert.Contains("NEW-", entries[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1_000_000_000)]
    [InlineData(0)]
    public async Task StartAbove999999999Is422(long start)
    {
        var refused = await SetAsync(Default with { StartValue = start }, expectedVersion: 0);

        Assert.Equal("numbering.start_invalid", refused.Error?.Code);
        Assert.Contains("/startValue", refused.Error!.Fields!.Keys);
    }

    [Theory]
    [InlineData("P-", 5, 0, 10_000_000_000)]
    [InlineData("P-", 12, 0, 1)]
    [InlineData("P-", 5, 2, 1)]
    public async Task TheTableRefusesAFormatOutOfBounds(string prefix, int digits, int yearPart, long start)
    {
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            app,
            $"""
            INSERT INTO numbering.series_formats (id, tenant_id, code, prefix, digits, year_part, start_value, enabled, version, updated_at)
            VALUES ('{Guid.CreateVersion7()}', '{_tenant.Value}', 'PRODUCT', '{prefix}', {digits}, {yearPart}, {start}, true, 1, now())
            """,
            Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
    }

    [Fact]
    public async Task CheckRefusesYear1999()
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() =>
            TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, _tenant, "FV", 1999, 0, Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        Assert.Equal("ck_number_series_year", refused.ConstraintName);
    }

    [Fact]
    public async Task AFormatCannotBeDeleted()
    {
        Assert.True((await SetAsync(Default, expectedVersion: 0)).IsSuccess);
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, "DELETE FROM numbering.series_formats", Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task OldNextAsyncRefusesYearZero()
    {
        // The counter of year 0 exists, so only the year check keeps a document from being numbered PRODUCT/0/0002.
        Assert.Equal("P-00001", await SavedAsync());
        var documents = new NumberSeriesService();
        await using var save = await OpenAsync();
        var transaction = save.Transaction.GetDbTransaction();

        Assert.Equal("numbering.year_invalid", (await documents.NextAsync(Product, 0, transaction, Ct)).Error?.Code);

        // Document numbers look as before.
        Assert.True((await documents.EnsureAsync("FV", "FV", 2026, transaction, Ct)).IsSuccess);
        Assert.Equal("FV/2026/0001", (await documents.NextAsync("FV", 2026, transaction, Ct)).Value);
    }

    [Theory]
    [InlineData("FV")]
    [InlineData("KOR")]
    [InlineData("MD")]
    [InlineData("MX")]
    [InlineData("YR")]
    [InlineData("IV")]
    [InlineData("XABCDEFGH")]
    [InlineData("product")]
    public async Task LegalSeriesIsRefused(string series)
    {
        await using var save = await OpenAsync();
        var service = save.Service();

        Assert.Equal("numbering.series_code_not_allowed", (await service.GetFormatAsync(series, Default, Ct)).Error?.Code);
        Assert.Equal("numbering.series_code_not_allowed", (await service.SetFormatAsync(series, Default, 0, Ct)).Error?.Code);
        Assert.Equal("numbering.series_code_not_allowed", (await service.PreviewAsync(series, Default, Day, TypedCodes.None.HighestAsync, TypedCodes.None.IsTakenAsync, Ct)).Error?.Code);
        Assert.Equal("numbering.series_code_not_allowed", (await save.AssignAsync(Default, series: series)).Error?.Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHeldCounterAnswersBusy(bool counterExists)
    {
        // The second save waits on the first one's new counter row, or on its lock of an existing one.
        if (counterExists)
        {
            await SavedAsync();
        }

        await using var holder = await OpenAsync();
        Assert.True((await holder.AssignAsync(Default)).IsSuccess);
        await using var waiting = await OpenAsync();
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        bound.CancelAfter(TestTimeouts.Scaled(TimeSpan.FromSeconds(20)));

        var watch = Stopwatch.StartNew();
        var refused = await waiting.AssignAsync(Default, cancellationToken: bound.Token);

        Assert.Equal("numbering.series_busy", refused.Error?.Code);
        Assert.True(watch.Elapsed < TestTimeouts.Scaled(TimeSpan.FromSeconds(10)), $"answered after {watch.Elapsed}");
    }

    private static string Code(int number) => string.Create(CultureInfo.InvariantCulture, $"P-{number:D5}");

    /// <summary>One record save: assigns a code and commits it.</summary>
    private async Task<string> SavedAsync(
        SeriesFormat? format = null,
        TypedCodes? typed = null,
        DateOnly? day = null,
        string series = Product,
        int? tries = null,
        TenantId? tenant = null)
    {
        await using var save = await OpenAsync(tenant);
        var assigned = await save.AssignAsync(format ?? Default, typed, day, series, tries);
        Assert.True(assigned.IsSuccess, assigned.Error?.Code);
        await save.Transaction.CommitAsync(Ct);
        return assigned.Value;
    }

    private async Task<string> PreviewAsync(TypedCodes? typed = null, SeriesFormat? format = null)
    {
        var codes = typed ?? TypedCodes.None;
        await using var scope = Scope(_tenant);
        return (await scope.ServiceProvider.GetRequiredService<ICodeSeriesService>()
            .PreviewAsync(Product, format ?? Default, Day, codes.HighestAsync, codes.IsTakenAsync, Ct)).Value;
    }

    private async Task<SeriesFormat> FormatAsync()
    {
        await using var scope = Scope(_tenant);
        return (await scope.ServiceProvider.GetRequiredService<ICodeSeriesService>().GetFormatAsync(Product, Default, Ct)).Value;
    }

    private async Task<Result<SeriesFormat>> SetAsync(SeriesFormat format, int expectedVersion)
    {
        await using var scope = Scope(_tenant);
        return await scope.ServiceProvider.GetRequiredService<ICodeSeriesService>().SetFormatAsync(Product, format, expectedVersion, Ct);
    }

    /// <summary>The company's counters as <c>year:last value</c>.</summary>
    private async Task<IReadOnlyList<string>> CountersAsync()
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT year || ':' || last_value FROM numbering.number_series WHERE tenant_id = '{_tenant.Value}' ORDER BY year",
            Ct);
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    private AsyncServiceScope Scope(TenantId tenant)
    {
        var scope = host.Harness.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.Current = tenant;
        context.UserId = Guid.CreateVersion7();
        return scope;
    }

    private async Task<Save> OpenAsync(TenantId? tenant = null)
    {
        var scope = Scope(tenant ?? _tenant);
        var db = scope.ServiceProvider.GetRequiredService<NumberingDbContext>();
        return new Save(scope, db, await db.Database.BeginTransactionAsync(Ct));
    }

    /// <summary>The open transaction of one record save, in a scope of its own.</summary>
    private sealed class Save(AsyncServiceScope scope, NumberingDbContext db, IDbContextTransaction transaction) : IAsyncDisposable
    {
        public IDbContextTransaction Transaction => transaction;

        public CodeSeriesService Service(int? tries = null)
        {
            var tenant = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            var clock = scope.ServiceProvider.GetRequiredService<IClock>();
            return tries is { } limit ? new(db, tenant, clock) { MaxFurtherTries = limit } : new(db, tenant, clock);
        }

        public Task<Result<string>> AssignAsync(
            SeriesFormat format,
            TypedCodes? typed = null,
            DateOnly? day = null,
            string series = Product,
            int? tries = null,
            CancellationToken? cancellationToken = null)
        {
            var codes = typed ?? TypedCodes.None;
            return Service(tries).AssignAsync(
                series,
                format,
                day ?? Day,
                codes.HighestAsync,
                codes.IsTakenAsync,
                transaction.GetDbTransaction(),
                cancellationToken ?? Ct);
        }

        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            await scope.DisposeAsync();
        }
    }

    /// <summary>The codes people typed, answering the callbacks the way the contract asks the owning module to.</summary>
    private sealed class TypedCodes(IEnumerable<string> codes)
    {
        private readonly HashSet<string> _codes = [.. codes];

        public static TypedCodes None { get; } = new([]);

        public Task<long> HighestAsync(string stem, CancellationToken cancellationToken) =>
            Task.FromResult(_codes
                .Where(code => code.StartsWith(stem, StringComparison.Ordinal))
                .Select(code => code[stem.Length..])
                .Where(rest => rest.Length is >= 1 and <= 9 && rest.All(char.IsAsciiDigit))
                .Select(rest => long.Parse(rest, CultureInfo.InvariantCulture))
                .DefaultIfEmpty(0)
                .Max());

        public Task<bool> IsTakenAsync(string code, CancellationToken cancellationToken) => Task.FromResult(_codes.Contains(code));
    }
}
