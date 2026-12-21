using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Rls;

/// <summary>
/// <c>identity.tenant_memberships</c> is the one tenant-owned table whose policies also admit a user's own rows
/// (<see cref="RlsSql.EnableForUserOrTenant"/>), so a user can list their companies before choosing one. The generic
/// <c>TenantTablesTests</c> proves the tenant half; this proves the user half, that the two do not widen each other, and the
/// write rules: a membership is created only inside its company, a user acting on their own row can only accept an invitation,
/// a company's administrator reaches only that company's rows, and nobody deletes a membership.
/// Users X and Y, companies A, B, C: X belongs to A and B, Y to A and C.
/// </summary>
public sealed class MembershipRlsTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private readonly Guid _x = Guid.NewGuid();
    private readonly Guid _y = Guid.NewGuid();
    private readonly TenantId _a = TenantId.New();
    private readonly TenantId _b = TenantId.New();
    private readonly TenantId _c = TenantId.New();

    [Fact]
    public async Task A_user_sees_their_own_memberships_and_the_members_of_the_current_company()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);

        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _a, cancellationToken, userId: _x);

        // X in A: X's own rows in A and B, and Y's row in A because A is the current company. Y in C stays hidden.
        Assert.Equal(Keys((_x, _a), (_x, _b), (_y, _a)), await VisibleAsync(connection, cancellationToken));
    }

    [Fact]
    public async Task A_user_without_a_company_sees_only_their_own_memberships()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);

        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant: null, cancellationToken, userId: _x);

        Assert.Equal(Keys((_x, _a), (_x, _b)), await VisibleAsync(connection, cancellationToken));
    }

    [Fact]
    public async Task Without_a_user_and_without_a_company_no_membership_is_visible()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);

        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant: null, cancellationToken);

        Assert.Empty(await VisibleAsync(connection, cancellationToken));
    }

    [Fact]
    public async Task A_user_cannot_add_or_change_a_membership_of_another_user_in_another_company()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _a, cancellationToken, userId: _x);

        var insert = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            connection,
            $"INSERT INTO identity.tenant_memberships (id, user_id, tenant_id, status, created_at) VALUES ('{Guid.NewGuid()}', '{Guid.NewGuid()}', '{_c.Value}', 'Active', now())",
            cancellationToken));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, insert.SqlState);
        Assert.Contains("row-level security", insert.MessageText, StringComparison.Ordinal);

        // Y's membership of C is not visible to X in A, so an UPDATE finds nothing to change.
        var updated = await TestDatabase.ExecuteAsync(
            connection,
            $"UPDATE identity.tenant_memberships SET status = 'Disabled' WHERE user_id = '{_y}' AND tenant_id = '{_c.Value}'",
            cancellationToken);
        Assert.Equal(0, updated);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        Assert.Equal(
            ["Active"],
            await TestDatabase.StringsAsync(owner, $"SELECT status FROM identity.tenant_memberships WHERE user_id = '{_y}' AND tenant_id = '{_c.Value}'", cancellationToken));
    }

    [Fact]
    public async Task A_user_without_a_company_cannot_insert_a_membership_for_any_company()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant: null, cancellationToken, userId: _x);

        // Not for another user, and not for themselves either: a membership is created by someone acting inside its company.
        foreach (var user in new[] { Guid.NewGuid(), _x })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
                connection,
                $"INSERT INTO identity.tenant_memberships (id, user_id, tenant_id, status, created_at) VALUES ('{Guid.NewGuid()}', '{user}', '{TenantId.New().Value}', 'Active', now())",
                cancellationToken));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
            Assert.Contains("row-level security", failure.MessageText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_user_acting_on_their_own_row_can_only_accept_an_invitation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var invited = TenantId.New();
        await SeedAsync(cancellationToken);
        await AddAsOwnerAsync(_x, invited, "Invited", cancellationToken);
        await using var asX = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant: null, cancellationToken, userId: _x);
        var own = $"user_id = '{_x}' AND tenant_id = '{invited.Value}'";

        await AssertRefusedAsync(asX, $"UPDATE identity.tenant_memberships SET status = 'Disabled' WHERE {own}", cancellationToken);
        await AssertRefusedAsync(asX, $"UPDATE identity.tenant_memberships SET status = 'Disabled' WHERE user_id = '{_x}' AND tenant_id = '{_a.Value}'", cancellationToken);
        await AssertRefusedAsync(asX, $"UPDATE identity.tenant_memberships SET tenant_id = '{_c.Value}' WHERE {own}", cancellationToken);
        await AssertRefusedAsync(asX, $"UPDATE identity.tenant_memberships SET user_id = '{_y}' WHERE {own}", cancellationToken);
        await AssertRefusedAsync(asX, $"UPDATE identity.tenant_memberships SET status = 'Active', invited_by_user_id = '{_x}' WHERE {own}", cancellationToken);
        Assert.Equal(["Invited"], await StatusAsync(_x, invited, cancellationToken));

        // Accepting is the one thing allowed.
        Assert.Equal(1, await TestDatabase.ExecuteAsync(asX, $"UPDATE identity.tenant_memberships SET status = 'Active' WHERE {own}", cancellationToken));
        Assert.Equal(["Active"], await StatusAsync(_x, invited, cancellationToken));
    }

    [Fact]
    public async Task A_user_can_accept_an_invitation_while_working_in_another_company()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var invited = TenantId.New();
        await SeedAsync(cancellationToken);
        await AddAsOwnerAsync(_x, invited, "Invited", cancellationToken);
        await using var inA = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _a, cancellationToken, userId: _x);

        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(inA, $"UPDATE identity.tenant_memberships SET status = 'Active' WHERE user_id = '{_x}' AND tenant_id = '{invited.Value}'", cancellationToken));
        Assert.Equal(["Active"], await StatusAsync(_x, invited, cancellationToken));
    }

    [Fact]
    public async Task A_company_administrator_can_disable_a_member_of_their_company_but_not_of_another()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);
        await using var admin = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _a, cancellationToken, userId: _x);

        Assert.Equal(1, await TestDatabase.ExecuteAsync(admin, $"UPDATE identity.tenant_memberships SET status = 'Disabled' WHERE user_id = '{_y}' AND tenant_id = '{_a.Value}'", cancellationToken));
        Assert.Equal(0, await TestDatabase.ExecuteAsync(admin, $"UPDATE identity.tenant_memberships SET status = 'Disabled' WHERE user_id = '{_y}' AND tenant_id = '{_c.Value}'", cancellationToken));

        // The company's rows can be disabled, not moved or handed to another user.
        await AssertRefusedAsync(admin, $"UPDATE identity.tenant_memberships SET tenant_id = '{_b.Value}' WHERE user_id = '{_y}' AND tenant_id = '{_a.Value}'", cancellationToken);
        await AssertRefusedAsync(admin, $"UPDATE identity.tenant_memberships SET user_id = '{Guid.NewGuid()}' WHERE user_id = '{_y}' AND tenant_id = '{_a.Value}'", cancellationToken);

        Assert.Equal(["Disabled"], await StatusAsync(_y, _a, cancellationToken));
        Assert.Equal(["Active"], await StatusAsync(_y, _c, cancellationToken));
    }

    [Fact]
    public async Task An_expired_invitation_cannot_be_accepted_outside_or_inside_its_company()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var invited = TenantId.New();
        await SeedAsync(cancellationToken);
        await AddAsOwnerAsync(_x, invited, "Invited", cancellationToken, expiresAt: "statement_timestamp() - interval '1 minute'");
        var own = $"user_id = '{_x}' AND tenant_id = '{invited.Value}'";

        // The user acting on their own row, with no company and with the invited company published: the database's clock decides.
        await using (var outside = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant: null, cancellationToken, userId: _x))
        {
            await AssertRefusedAsync(outside, $"UPDATE identity.tenant_memberships SET status = 'Active' WHERE {own}", cancellationToken);
        }

        await using (var inside = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, invited, cancellationToken, userId: _x))
        {
            await AssertRefusedAsync(inside, $"UPDATE identity.tenant_memberships SET status = 'Active' WHERE {own}", cancellationToken);
        }

        Assert.Equal(["Invited"], await StatusAsync(_x, invited, cancellationToken));
    }

    [Fact]
    public async Task Only_a_pending_invitation_is_revoked_and_a_revoked_one_can_only_be_sent_again()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var z = Guid.NewGuid();
        await SeedAsync(cancellationToken);
        await AddAsOwnerAsync(z, _a, "Invited", cancellationToken);
        await using var admin = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _a, cancellationToken, userId: _x);
        var member = $"user_id = '{_y}' AND tenant_id = '{_a.Value}'";
        var pending = $"user_id = '{z}' AND tenant_id = '{_a.Value}'";

        // A member is offboarded by disabling, never by revoking.
        await AssertRefusedAsync(admin, $"UPDATE identity.tenant_memberships SET status = 'Revoked' WHERE {member}", cancellationToken);

        Assert.Equal(1, await TestDatabase.ExecuteAsync(admin, $"UPDATE identity.tenant_memberships SET status = 'Revoked', invitation_nonce = NULL WHERE {pending}", cancellationToken));
        await AssertRefusedAsync(admin, $"UPDATE identity.tenant_memberships SET status = 'Active' WHERE {pending}", cancellationToken);
        await AssertRefusedAsync(admin, $"UPDATE identity.tenant_memberships SET status = 'Disabled' WHERE {pending}", cancellationToken);

        // The invited user cannot bring it back from outside the company; the company can send it again.
        await using (var asZ = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant: null, cancellationToken, userId: z))
        {
            await AssertRefusedAsync(asZ, $"UPDATE identity.tenant_memberships SET status = 'Invited' WHERE {pending}", cancellationToken);
        }

        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                admin,
                $"UPDATE identity.tenant_memberships SET status = 'Invited', expires_at = statement_timestamp() + interval '1 day', invitation_nonce = uuid_send(gen_random_uuid()) WHERE {pending}",
                cancellationToken));
        Assert.Equal(["Invited"], await StatusAsync(z, _a, cancellationToken));
        Assert.Equal(["Active"], await StatusAsync(_y, _a, cancellationToken));
    }

    [Fact]
    public async Task A_pending_invitation_needs_an_expiry_and_a_nonce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        await using var transaction = await owner.BeginTransactionAsync(cancellationToken);
        await TestDatabase.ExecuteAsync(owner, "SET LOCAL session_replication_role = replica", cancellationToken);

        // Replica mode switches off triggers and foreign keys, not CHECK constraints: the row itself is refused.
        var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_memberships (id, user_id, tenant_id, status, created_at, expires_at, invitation_nonce) VALUES ('{Guid.NewGuid()}', '{_x}', '{_a.Value}', 'Invited', now(), NULL, uuid_send(gen_random_uuid()))",
            cancellationToken));
        Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
        Assert.Equal("ck_tenant_memberships_invitation", failure.ConstraintName);
    }

    [Fact]
    public async Task The_guard_trigger_is_enabled_after_the_migrations()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);

        Assert.Equal(
            ["O"],
            await TestDatabase.StringsAsync(
                owner,
                "SELECT tgenabled::text FROM pg_trigger WHERE tgrelid = 'identity.tenant_memberships'::regclass AND tgname = 'guard_memberships'",
                cancellationToken));
    }

    [Fact]
    public async Task The_app_role_cannot_delete_a_membership()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);
        await using var admin = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _a, cancellationToken, userId: _x);

        var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            admin,
            $"DELETE FROM identity.tenant_memberships WHERE tenant_id = '{_a.Value}'",
            cancellationToken));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
        Assert.Contains("permission denied for table", failure.MessageText, StringComparison.Ordinal);
        Assert.Equal(["Active"], await StatusAsync(_y, _a, cancellationToken));
    }

    [Fact]
    public async Task The_interceptor_publishes_the_user_to_every_context_query()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);
        await using var provider = BuildProvider(postgres.AppConnectionString);

        var seenByX = await ReadAsync(provider, user: _x, cancellationToken);
        var seenByNobody = await ReadAsync(provider, user: null, cancellationToken);

        Assert.Equal(Keys((_x, _a), (_x, _b)), seenByX);
        Assert.Empty(seenByNobody);
    }

    [Fact]
    public async Task A_pooled_connection_never_carries_the_previous_user()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);

        // One physical connection, and Npgsql's own reset-on-close disabled: only the interceptor's reset can clear the user.
        // The context applies Database:MaximumPoolSize to the string, so the pool is pinned there too; otherwise EF would use a
        // pool of its own and the plain connection below would never meet the connection EF used.
        var pinned = new NpgsqlConnectionStringBuilder(postgres.AppConnectionString)
        {
            MaxPoolSize = 1,
            NoResetOnClose = true,
        }.ConnectionString;
        await using var provider = BuildProvider(pinned, maximumPoolSize: 1);

        Assert.Equal(Keys((_x, _a), (_x, _b)), await ReadAsync(provider, user: _x, cancellationToken));

        // The same physical connection, used by code that does not go through the interceptor and has no user.
        await using var plain = new NpgsqlConnection(pinned);
        await plain.OpenAsync(cancellationToken);
        Assert.Empty(await VisibleAsync(plain, cancellationToken));
    }

    private ServiceProvider BuildProvider(string runtimeConnectionString, int? maximumPoolSize = null)
    {
        var services = new ServiceCollection();
        services.AddModuleDbContext<IdentityDbContext>(postgres.BuildConfiguration(runtimeConnectionString, maximumPoolSize));
        return services.BuildServiceProvider();
    }

    private static async Task<List<string>> ReadAsync(ServiceProvider provider, Guid? user, CancellationToken cancellationToken)
    {
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().UserId = user;
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var rows = await context.Memberships.Select(m => new { m.UserId, m.TenantId }).ToListAsync(cancellationToken);
        return [.. rows.Select(row => Key(row.UserId, row.TenantId)).Order(StringComparer.Ordinal)];
    }

    /// <summary>Seeds through the owner connection (a superuser, so row-level security does not apply) with foreign keys switched off.</summary>
    private async Task SeedAsync(CancellationToken cancellationToken)
    {
        foreach (var (user, tenant) in new[] { (_x, _a), (_x, _b), (_y, _a), (_y, _c) })
        {
            await AddAsOwnerAsync(user, tenant, "Active", cancellationToken);
        }
    }

    /// <summary>
    /// Seeds one membership. A pending invitation carries what the table demands of one (<c>ck_tenant_memberships_invitation</c>): an
    /// expiry, by default a day after the database's clock, and a nonce.
    /// </summary>
    private async Task AddAsOwnerAsync(
        Guid user,
        TenantId tenant,
        string status,
        CancellationToken cancellationToken,
        string expiresAt = "statement_timestamp() + interval '1 day'")
    {
        var invitation = status == "Invited" ? $"{expiresAt}, uuid_send(gen_random_uuid())" : "NULL, NULL";
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        await using var transaction = await owner.BeginTransactionAsync(cancellationToken);
        await TestDatabase.ExecuteAsync(owner, "SET LOCAL session_replication_role = replica", cancellationToken);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_memberships (id, user_id, tenant_id, status, created_at, expires_at, invitation_nonce) VALUES ('{Guid.NewGuid()}', '{user}', '{tenant.Value}', '{status}', now(), {invitation})",
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<List<string>> StatusAsync(Guid user, TenantId tenant, CancellationToken cancellationToken)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT status FROM identity.tenant_memberships WHERE user_id = '{user}' AND tenant_id = '{tenant.Value}'",
            cancellationToken);
    }

    /// <summary>The guard trigger refuses the statement: <c>restrict_violation</c>, not a policy failure and not a missing privilege.</summary>
    private static async Task AssertRefusedAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(connection, sql, cancellationToken));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, failure.SqlState);
    }

    private static Task<List<string>> VisibleAsync(NpgsqlConnection connection, CancellationToken cancellationToken) =>
        TestDatabase.StringsAsync(
            connection,
            "SELECT user_id::text || '/' || tenant_id::text FROM identity.tenant_memberships ORDER BY 1",
            cancellationToken);

    private static string Key(Guid user, TenantId tenant) => $"{user}/{tenant.Value}";

    private static List<string> Keys(params (Guid User, TenantId Tenant)[] pairs) =>
        [.. pairs.Select(pair => Key(pair.User, pair.Tenant)).Order(StringComparer.Ordinal)];
}
