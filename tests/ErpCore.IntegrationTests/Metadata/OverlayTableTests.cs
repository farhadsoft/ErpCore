using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// The overlay tables as the database holds them: a version row is append-only for every role (the runtime role has no UPDATE or
/// DELETE grant, and the trigger refuses both for the owner as well), and the head is updatable but never deletable.
/// </summary>
public sealed class OverlayTableTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_written_overlay_version_cannot_be_changed_or_removed()
    {
        var tenant = TenantId.New();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await SeedVersionAsync(owner, tenant);

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        foreach (var statement in new[]
                 {
                     "UPDATE metadata.entity_overlays SET document = '{}'::jsonb",
                     "DELETE FROM metadata.entity_overlays",
                     "TRUNCATE metadata.entity_overlays",
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, statement, Ct));

            // The runtime role has no grant for it, so the trigger is never reached.
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
        }

        // The owner needs no grant: only the trigger keeps the version immutable for it.
        foreach (var statement in new[]
                 {
                     "UPDATE metadata.entity_overlays SET document = '{}'::jsonb",
                     "DELETE FROM metadata.entity_overlays",
                     "TRUNCATE metadata.entity_overlays",
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(owner, statement, Ct));

            Assert.Equal(PostgresErrorCodes.RestrictViolation, failure.SqlState);
            Assert.Contains("metadata.entity_overlays is append-only", failure.MessageText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_head_can_move_but_not_be_deleted()
    {
        var tenant = TenantId.New();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await SeedHeadAsync(owner, tenant, "customer");

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(app, "UPDATE metadata.entity_overlay_heads SET active_version = 0", Ct));

        var failure = await Assert.ThrowsAsync<PostgresException>(() =>
            TestDatabase.ExecuteAsync(app, "DELETE FROM metadata.entity_overlay_heads", Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
    }

    private static async Task SeedVersionAsync(NpgsqlConnection connection, TenantId tenant)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO metadata.entity_overlays
              (id, tenant_id, entity, version, based_on, document, kind, created_at, created_by)
            VALUES (@id, @tenant, 'customer', 1, 0, @document::jsonb, 'change', now(), NULL)
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("document", """{"label":{"en":"Client"}}""");
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task SeedHeadAsync(NpgsqlConnection connection, TenantId tenant, string entity)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO metadata.entity_overlay_heads
              (id, tenant_id, entity, active_version, latest_version, updated_at)
            VALUES (@id, @tenant, @entity, 1, 1, now())
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("entity", entity);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
