using System.Net;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Api;

/// <summary>
/// The database restarts and is healthy again (ERPCO-651): the app still holds connections that are dead, and <c>/health</c> takes one of
/// them. That is no reason to answer 503, which makes a proxy take a working app out of service.
/// </summary>
public sealed class HealthAfterRestartTests(PostgresFixture postgres, SharedHost host) : IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_connection_the_restart_closed_does_not_make_the_app_unhealthy()
    {
        var harness = await host.EnsureStartedAsync(postgres);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

        // Several times: which of the pool's dead connections a check gets is up to the pool.
        for (var round = 1; round <= 5; round++)
        {
            using (var before = await harness.Client.GetAsync("/health", Ct))
            {
                Assert.Equal(HttpStatusCode.OK, before.StatusCode);
            }

            // What a restart does to every connection of the app (57P01).
            var closed = await TestDatabase.CountAsync(
                owner,
                "SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid() AND backend_type = 'client backend'",
                Ct);
            Assert.True(closed > 0, "the app held no connection");

            using var after = await harness.Client.GetAsync("/health", Ct);
            Assert.True(after.StatusCode == HttpStatusCode.OK, $"round {round}: {(int)after.StatusCode} {await after.Content.ReadAsStringAsync(Ct)}");
        }
    }
}
