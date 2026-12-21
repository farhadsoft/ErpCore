using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// <c>AddInvitationExpiry</c> is a data migration on existing companies: every pending invitation gets an expiry fourteen days after
/// the migration and a nonce, with the guard trigger switched off for that one statement and on again afterwards. It runs as the
/// table owner that bypasses row-level security (the role <see cref="DatabaseMigrator"/> demands), not as a superuser, and its Down
/// turns a revoked invitation into a disabled membership, which loses the difference between the two.
/// </summary>
public sealed class InvitationExpiryMigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Before = "20261129190000_GrantReportingPermissions";

    private const string ProbePassword = "probe";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Pending_invitations_get_an_expiry_and_a_nonce_and_the_guard_stays_on()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, Before, role);
            var tenant = Guid.CreateVersion7();
            var invited = Guid.CreateVersion7();
            var member = Guid.CreateVersion7();
            await SeedAsync(database, (invited, tenant, "Invited"), (member, tenant, "Active"));

            var start = await ScalarAsync<DateTime>(DatabaseConnection(database), "SELECT statement_timestamp()");
            await MigrateAsync(database, target: null, role);
            var end = await ScalarAsync<DateTime>(DatabaseConnection(database), "SELECT statement_timestamp()");

            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            var expiresAt = await ScalarAsync<DateTime>(owner, $"SELECT expires_at FROM identity.tenant_memberships WHERE user_id = '{invited}'");
            Assert.InRange(expiresAt, start.AddDays(14), end.AddDays(14));
            Assert.Equal(32, await ScalarAsync<int>(owner, $"SELECT length(invitation_nonce) FROM identity.tenant_memberships WHERE user_id = '{invited}'"));
            Assert.True(await ScalarAsync<bool>(owner, $"SELECT expires_at IS NULL AND invitation_nonce IS NULL FROM identity.tenant_memberships WHERE user_id = '{member}'"));

            Assert.Equal("O", await GuardStateAsync(owner));
            Assert.True(await ScalarAsync<bool>(owner, "SELECT convalidated FROM pg_constraint WHERE conname = 'ck_tenant_memberships_invitation'"));

            // The trigger is on again: the invited user acting on their own row still cannot do anything but accept.
            await using var app = await TestDatabase.OpenAppConnectionAsync(
                new NpgsqlConnectionStringBuilder(postgres.AppConnectionString) { Database = database }.ConnectionString,
                tenant: null,
                Ct,
                userId: invited);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
                app,
                $"UPDATE identity.tenant_memberships SET status = 'Disabled' WHERE user_id = '{invited}'",
                Ct));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Down_turns_a_revoked_invitation_into_a_disabled_membership_and_keeps_the_guard_on()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            var tenant = Guid.CreateVersion7();
            var revoked = Guid.CreateVersion7();
            await SeedAsync(database, (revoked, tenant, "Revoked"));

            await MigrateAsync(database, Before, role);

            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            Assert.Equal(["Disabled"], await TestDatabase.StringsAsync(owner, $"SELECT status FROM identity.tenant_memberships WHERE user_id = '{revoked}'", Ct));
            Assert.Equal("O", await GuardStateAsync(owner));
            Assert.Equal(
                0L,
                await TestDatabase.CountAsync(
                    owner,
                    "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'tenant_memberships' AND column_name IN ('expires_at', 'invitation_nonce')",
                    Ct));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    private static Task<string> GuardStateAsync(NpgsqlConnection connection) =>
        ScalarAsync<string>(
            connection,
            "SELECT tgenabled::text FROM pg_trigger WHERE tgrelid = 'identity.tenant_memberships'::regclass AND tgname = 'guard_memberships'");

    private async Task MigrateAsync(string database, string? target, string username)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        options.UseErpPostgres(DatabaseConnection(database, username), typeof(IdentityDbContext));

        await using var context = new IdentityDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    /// <summary>Membership rows through the superuser with foreign keys and the guard switched off: the users and companies need not exist.</summary>
    private async Task SeedAsync(string database, params (Guid User, Guid Tenant, string Status)[] rows)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnection(database));
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(connection, "SET LOCAL session_replication_role = replica", Ct);
        foreach (var (user, tenant, status) in rows)
        {
            await TestDatabase.ExecuteAsync(
                connection,
                $"INSERT INTO identity.tenant_memberships (id, user_id, tenant_id, status, created_at) VALUES ('{Guid.CreateVersion7()}', '{user}', '{tenant}', '{status}', now())",
                Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private async Task<string> CreateDatabaseAsync(string owner)
    {
        var database = $"erpcore_invite_{Guid.NewGuid():N}";
        await ExecuteAsync(postgres.MigrationsConnectionString, $"CREATE DATABASE \"{database}\" OWNER \"{owner}\"");
        return database;
    }

    private async Task DropDatabaseAsync(string database)
    {
        // Only the pools this class opened to the throwaway database: clearing every pool would close connections other classes
        // are using. Any pool missed here holds connections the forced drop has already ended, and is never used again.
        foreach (var connectionString in _issued.Where(issued => issued.Database == database).Select(issued => issued.ConnectionString))
        {
            NpgsqlConnection.ClearPool(new NpgsqlConnection(connectionString));
        }

        await ExecuteAsync(postgres.MigrationsConnectionString, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
    }

    /// <summary>The production shape of the migrations role: the owner, bypassing row-level security, but not a superuser.</summary>
    private async Task<string> CreateRoleAsync()
    {
        var role = $"erpcore_invite_owner_{Guid.NewGuid():N}"[..32];
        await ExecuteAsync(postgres.MigrationsConnectionString, $"""
            CREATE ROLE {role} WITH LOGIN PASSWORD '{ProbePassword}' NOSUPERUSER BYPASSRLS NOCREATEDB NOCREATEROLE;
            """);
        return role;
    }

    private async Task DropRoleAsync(string role) =>
        await ExecuteAsync(postgres.MigrationsConnectionString, $"DROP ROLE IF EXISTS {role}");

    private readonly System.Collections.Concurrent.ConcurrentBag<(string Database, string ConnectionString)> _issued = [];

    private string DatabaseConnection(string database, string? username = null)
    {
        var builder = new NpgsqlConnectionStringBuilder(postgres.MigrationsConnectionString) { Database = database };
        if (username is not null)
        {
            builder.Username = username;
            builder.Password = ProbePassword;
        }

        _issued.Add((database, builder.ConnectionString));
        return builder.ConnectionString;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        return await ScalarAsync<T>(connection, sql);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
