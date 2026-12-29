using ErpCore.Api;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// <c>AddWorkerSignIn</c> refuses what it cannot do safely, with a sentence: two accounts that share an email address stop the way
/// up, and a worker's account stops the way down, where it could not be told from an account that waits for its confirmation.
/// </summary>
public sealed class WorkerSignInMigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Before = "20261224230500_AddShopManagerRole";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_shared_address_stops_the_way_up_and_a_worker_stops_the_way_down()
    {
        await MigrateAsync(Before);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var second = Guid.CreateVersion7();
        await AddUserAsync(owner, Guid.CreateVersion7(), "one");
        await AddUserAsync(owner, second, "two");

        var shared = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(target: null));
        Assert.Contains("share one normalized_email", shared.MessageText, StringComparison.Ordinal);
        // What `logs erpcore-migrate` prints: the sentence itself, not only the code (GH #1651).
        Assert.Equal($"SQLSTATE P0001: {shared.MessageText}", Log.MigrationsFailureReason(shared));

        await TestDatabase.ExecuteAsync(owner, $"DELETE FROM identity.\"AspNetUsers\" WHERE id = '{second}'", Ct);
        await MigrateAsync(target: null);

        var tenant = Guid.CreateVersion7();
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenants (id, name, country_code, base_currency, created_at) VALUES ('{tenant}', 'Acme', 'PL', 'PLN', now())",
            Ct);
        await TestDatabase.ExecuteAsync(owner, $"UPDATE identity.\"AspNetUsers\" SET worker_of = '{tenant}'", Ct);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));
        Assert.Contains("cannot be rolled back", refused.MessageText, StringComparison.Ordinal);

        await TestDatabase.ExecuteAsync(owner, "UPDATE identity.\"AspNetUsers\" SET worker_of = NULL", Ct);
        await MigrateAsync(Before);
        await MigrateAsync(target: null);
    }

    private static Task<int> AddUserAsync(NpgsqlConnection owner, Guid id, string name) =>
        TestDatabase.ExecuteAsync(
            owner,
            $"""
            INSERT INTO identity."AspNetUsers" (id, user_name, normalized_user_name, email, normalized_email, email_confirmed,
                phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count)
            VALUES ('{id}', '{name}', '{name.ToUpperInvariant()}', 'same@example.com', 'SAME@EXAMPLE.COM', false, false, false, true, 0)
            """,
            Ct);

    private async Task MigrateAsync(string? target)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        options.UseErpPostgres(postgres.MigrationsConnectionString, typeof(IdentityDbContext));

        await using var context = new IdentityDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }
}
