using System.Data;
using System.Data.Common;
using ErpCore.Modules.Numbering.Application;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Numbering;

public sealed class NumberSeriesServiceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private readonly NumberSeriesService _service = new();

    [Fact]
    public async Task Two_hundred_concurrent_callers_get_every_number_exactly_once()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        await TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, tenant, "FV", 2026, 0, cancellationToken);

        var numbers = await Task.WhenAll(Enumerable.Range(0, 200).Select(async _ =>
        {
            // Each caller is a separate "document save": its own connection and transaction.
            await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var number = (await _service.NextAsync("FV", 2026, transaction, cancellationToken)).Value;
            await transaction.CommitAsync(cancellationToken);
            return number;
        }));

        var expected = Enumerable.Range(1, 200).Select(i => $"FV/2026/{i:D4}");
        Assert.Equal(expected, numbers.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_failed_document_save_releases_its_number()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        await TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, tenant, "FV", 2026, 0, cancellationToken);

        // T1 allocates a number, then its document save fails (a second FV/2026 series violates the unique index) and it rolls back.
        await using (var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, cancellationToken))
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
        {
            Assert.Equal("FV/2026/0001", (await _service.NextAsync("FV", 2026, transaction, cancellationToken)).Value);

            await using var failingSave = new NpgsqlCommand(
                """
                INSERT INTO numbering.number_series (id, tenant_id, code, prefix, year, last_value)
                VALUES (@id, @tenant, 'FV', 'FV', 2026, 0)
                """,
                connection,
                transaction);
            failingSave.Parameters.AddWithValue("id", Guid.CreateVersion7());
            failingSave.Parameters.AddWithValue("tenant", tenant.Value);
            var failure = await Assert.ThrowsAsync<PostgresException>(() => failingSave.ExecuteNonQueryAsync(cancellationToken));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, failure.SqlState);

            await transaction.RollbackAsync(cancellationToken);
        }

        // T2 gets the number T1 released; T3 continues without a gap.
        Assert.Equal("FV/2026/0001", await NextInNewTransactionAsync(tenant, cancellationToken));
        Assert.Equal("FV/2026/0002", await NextInNewTransactionAsync(tenant, cancellationToken));
    }

    [Fact]
    public async Task A_series_that_does_not_exist_is_reported()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var result = await _service.NextAsync("FV", 2026, transaction, cancellationToken);

        Assert.Equal("numbering.series_not_found", result.Error?.Code);
    }

    [Fact]
    public async Task A_missing_series_leaves_the_transaction_usable_and_consumes_no_number()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        await TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, tenant, "FV", 2026, 0, cancellationToken);
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Assert.True((await _service.NextAsync("MISSING", 2026, transaction, cancellationToken)).IsFailure);

        // The caller carries on in the same transaction: the failed lookup neither broke it nor used up a number.
        Assert.Equal("FV/2026/0001", (await _service.NextAsync("FV", 2026, transaction, cancellationToken)).Value);
        await transaction.CommitAsync(cancellationToken);
    }

    [Fact]
    public async Task Another_tenants_series_is_not_found()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, TenantId.New(), "OTHER", 2026, 0, cancellationToken);
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var result = await _service.NextAsync("OTHER", 2026, transaction, cancellationToken);

        Assert.Equal("numbering.series_not_found", result.Error?.Code);
    }

    [Fact]
    public async Task A_transaction_without_a_connection_is_rejected()
    {
        using var detached = new DetachedTransaction();

        await Assert.ThrowsAsync<ArgumentException>(() => _service.NextAsync("FV", 2026, detached, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EnsureAsync_creates_the_series_and_a_second_ensure_keeps_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Assert.True((await _service.EnsureAsync("FV", "FV", 2026, transaction, cancellationToken)).IsSuccess);
        Assert.Equal("FV/2026/0001", (await _service.NextAsync("FV", 2026, transaction, cancellationToken)).Value);

        // The second document of the kind finds the series already there: no duplicate row, no reset, and the stored prefix wins.
        Assert.True((await _service.EnsureAsync("FV", "XX", 2026, transaction, cancellationToken)).IsSuccess);
        Assert.Equal("FV/2026/0002", (await _service.NextAsync("FV", 2026, transaction, cancellationToken)).Value);

        await transaction.CommitAsync(cancellationToken);
    }

    [Fact]
    public async Task EnsureAfterAsync_continues_past_the_given_number_and_never_moves_an_existing_series()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Assert.True((await _service.EnsureAfterAsync("SF", "SF", 2026, 7, transaction, cancellationToken)).IsSuccess);
        Assert.Equal("SF/2026/0008", (await _service.NextAsync("SF", 2026, transaction, cancellationToken)).Value);

        // A later caller with an older or a higher count changes nothing: the series counts on from where it is.
        Assert.True((await _service.EnsureAfterAsync("SF", "SF", 2026, 2, transaction, cancellationToken)).IsSuccess);
        Assert.True((await _service.EnsureAfterAsync("SF", "SF", 2026, 90, transaction, cancellationToken)).IsSuccess);
        Assert.Equal("SF/2026/0009", (await _service.NextAsync("SF", 2026, transaction, cancellationToken)).Value);

        await transaction.CommitAsync(cancellationToken);
    }

    [Fact]
    public async Task EnsureAsync_disappears_with_the_callers_transaction()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        await using (var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, cancellationToken))
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
        {
            Assert.True((await _service.EnsureAsync("KOR", "KOR", 2026, transaction, cancellationToken)).IsSuccess);
            Assert.Equal("KOR/2026/0001", (await _service.NextAsync("KOR", 2026, transaction, cancellationToken)).Value);
            await transaction.RollbackAsync(cancellationToken);
        }

        // A refused first document takes its series with it: nothing is left behind, so the next caller starts at 0001.
        await using var check = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, cancellationToken);
        await using var checkTransaction = await check.BeginTransactionAsync(cancellationToken);
        Assert.Equal("numbering.series_not_found", (await _service.NextAsync("KOR", 2026, checkTransaction, cancellationToken)).Error?.Code);
    }

    [Fact]
    public async Task EnsureAsync_for_one_tenant_creates_nothing_for_another()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = TenantId.New();
        var second = TenantId.New();
        await using (var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, first, cancellationToken))
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
        {
            Assert.True((await _service.EnsureAsync("FV", "FV", 2026, transaction, cancellationToken)).IsSuccess);
            await transaction.CommitAsync(cancellationToken);
        }

        await using var other = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, second, cancellationToken);
        await using var otherTransaction = await other.BeginTransactionAsync(cancellationToken);

        // Row-level security hides the first tenant's series; the second tenant's own series starts from 0001.
        Assert.Equal("numbering.series_not_found", (await _service.NextAsync("FV", 2026, otherTransaction, cancellationToken)).Error?.Code);
        Assert.True((await _service.EnsureAsync("FV", "FV", 2026, otherTransaction, cancellationToken)).IsSuccess);
        Assert.Equal("FV/2026/0001", (await _service.NextAsync("FV", 2026, otherTransaction, cancellationToken)).Value);
    }

    [Fact]
    public async Task Fifty_concurrent_first_documents_get_every_number_exactly_once()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();

        var numbers = await Task.WhenAll(Enumerable.Range(0, 50).Select(async _ =>
        {
            // Each caller is a separate first document: its own connection and transaction, no series seeded beforehand.
            await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            Assert.True((await _service.EnsureAsync("FV", "FV", 2026, transaction, cancellationToken)).IsSuccess);
            var number = (await _service.NextAsync("FV", 2026, transaction, cancellationToken)).Value;
            await transaction.CommitAsync(cancellationToken);
            return number;
        }));

        var expected = Enumerable.Range(1, 50).Select(i => $"FV/2026/{i:D4}");
        Assert.Equal(expected, numbers.Order(StringComparer.Ordinal));
    }

    private async Task<string> NextInNewTransactionAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var number = (await _service.NextAsync("FV", 2026, transaction, cancellationToken)).Value;
        await transaction.CommitAsync(cancellationToken);
        return number;
    }

    private sealed class DetachedTransaction : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

        protected override DbConnection? DbConnection => null;

        public override void Commit() => throw new NotSupportedException();

        public override void Rollback() => throw new NotSupportedException();
    }
}
