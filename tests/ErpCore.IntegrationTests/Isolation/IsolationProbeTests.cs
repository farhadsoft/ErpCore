using Npgsql;

namespace ErpCore.IntegrationTests.Isolation;

/// <summary>
/// Guards the database per test class inside one test, so no shard split or process boundary can hide a regression:
/// two fixtures from the run's server each create the same table. Were they given one database, the second CREATE TABLE would
/// fail on a table that already exists.
/// </summary>
public sealed class IsolationProbeTests(PostgresServer server)
{
    [Fact]
    public async Task Each_test_class_gets_a_database_of_its_own()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = new PostgresFixture(server);
        var second = new PostgresFixture(server);
        try
        {
            await first.InitializeAsync();
            await second.InitializeAsync();
            await CreateProbeTableAsync(first, ct);
            await CreateProbeTableAsync(second, ct);
        }
        finally
        {
            await second.DisposeAsync();
            await first.DisposeAsync();
        }
    }

    private static async Task CreateProbeTableAsync(PostgresFixture fixture, CancellationToken ct)
    {
        await using var owner = new NpgsqlConnection(fixture.MigrationsConnectionString);
        await owner.OpenAsync(ct);
        await using var command = new NpgsqlCommand("CREATE TABLE public.isolation_probe (id integer PRIMARY KEY)", owner);
        await command.ExecuteNonQueryAsync(ct);
    }
}
