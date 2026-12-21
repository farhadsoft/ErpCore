using ErpCore.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace ErpCore.IntegrationTests;

/// <summary>
/// Migrations run by a database owner that is not a superuser. Each test starts its own PostgreSQL 17 server: the custodian roles
/// are cluster-wide, and the shared server already has them, created by a superuser.
/// </summary>
public sealed class NonSuperuserOwnerTests
{
    private const string Sweeper = "erpcore_idempotency_sweeper";
    private const string Maintainer = "erpcore_audit_maintainer";
    private const string Password = "owner_test";

    private static readonly string[] AuditFunctions =
    [
        "audit.erase_subject(uuid, text[], text, boolean)",
        "audit.erase_global_subject(text[], text, boolean)",
        "audit.purge_before(timestamptz, text, text, boolean, integer, uuid, text, text)",
        "audit.erase_network_before(timestamptz, text, boolean, integer, uuid, text)",
        "audit.erase_values(jsonb, text[])",
        "audit.network_match(jsonb)",
    ];

    private static readonly string[] Sweeps =
    [
        "sales.sweep_idempotency_keys()",
        "inventory.sweep_idempotency_keys()",
        "payments.sweep_idempotency_keys()",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("INHERIT", "WITH SET TRUE, INHERIT FALSE")]
    [InlineData("NOINHERIT", "")]
    public async Task An_owner_that_may_set_but_not_inherit_the_custodian_roles_leaves_the_functions_closed(string inherit, string options)
    {
        await using var server = await StartAsync();
        await CreateCustodiansAsync(server);
        var owner = await server.OwnerAsync("erpcore_owner", $"NOCREATEROLE {inherit}");
        await ExecuteAsync(server.Root, $"GRANT {Sweeper}, {Maintainer} TO erpcore_owner {options}");

        await MigrateAsync(owner);

        await AssertCustodyAsync(server, owner);
    }

    [Fact]
    public async Task An_owner_with_CREATEROLE_migrates_a_new_cluster_and_keeps_no_hold_on_the_custodians()
    {
        await using var server = await StartAsync();
        var owner = await server.OwnerAsync("erpcore_owner", "CREATEROLE");

        await MigrateAsync(owner);

        await AssertCustodyAsync(server, owner);
        Assert.Empty(await StringsAsync(server.Admin, $"""
            SELECT r.rolname || ' in ' || g.rolname FROM pg_auth_members m
            JOIN pg_roles r ON r.oid = m.member JOIN pg_roles g ON g.oid = m.roleid
            WHERE g.rolname IN ('{Maintainer}', '{Sweeper}') AND (m.set_option OR m.inherit_option)
            """));
    }

    [Fact]
    public async Task An_upgrade_closes_the_functions_of_a_database_migrated_open()
    {
        await using var server = await StartAsync();
        await CreateCustodiansAsync(server);
        var owner = await server.OwnerAsync("erpcore_owner", "NOCREATEROLE");
        await ExecuteAsync(server.Root, $"GRANT {Sweeper}, {Maintainer} TO erpcore_owner WITH SET TRUE, INHERIT FALSE");
        await MigrateAsync(owner);
        await OpenAsEarlierReleasesLeftItAsync(server);
        Assert.True(await BoolAsync(server.App, $"SELECT has_function_privilege('{AuditFunctions[2]}', 'EXECUTE')"));

        await MigrateAsync(owner);

        await AssertCustodyAsync(server, owner);
        Assert.Empty(await StringsAsync(server.Admin, $"""
            SELECT g.rolname FROM pg_auth_members m JOIN pg_roles g ON g.oid = m.roleid
            WHERE m.member = 'erpcore_owner'::regrole AND g.rolname = '{Maintainer}' AND m.grantor = 'erpcore_owner'::regrole
            """));
    }

    [Fact]
    public async Task The_repair_needs_nothing_when_the_grants_are_right_and_names_the_grant_when_it_cannot_repair()
    {
        await using var server = await StartAsync();
        await CreateCustodiansAsync(server);
        var owner = await server.OwnerAsync("erpcore_owner", "NOCREATEROLE");
        await ExecuteAsync(server.Root, $"GRANT {Sweeper}, {Maintainer} TO erpcore_owner WITH SET TRUE, INHERIT FALSE");
        await MigrateAsync(owner);
        await ExecuteAsync(server.Root, $"REVOKE {Maintainer} FROM erpcore_owner");

        await ExecuteAsync(server.Admin, ForgetRepair);
        await MigrateAsync(owner);
        await AssertCustodyAsync(server, owner);

        await OpenAsEarlierReleasesLeftItAsync(server);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(owner));
        Assert.Contains("need repair", refused.MessageText, StringComparison.Ordinal);
        Assert.Contains($"GRANT {Maintainer} TO erpcore_owner WITH SET TRUE, INHERIT FALSE", refused.Hint, StringComparison.Ordinal);
        Assert.True(await BoolAsync(server.App, $"SELECT has_function_privilege('{AuditFunctions[2]}', 'EXECUTE')"));
    }

    [Fact]
    public async Task An_owner_that_cannot_take_the_custodian_roles_fails_without_a_half_migrated_module()
    {
        await using var server = await StartAsync();
        await CreateCustodiansAsync(server);
        var owner = await server.OwnerAsync("erpcore_owner", "NOCREATEROLE");

        // The fixture migrates the modules in ordinal order, so Audit, whose maintenance migration is the first to hand functions to a
        // custodian role, is refused before Inventory, Payments or Sales runs. Sales first would already have created
        // sales.instance_sends_since in an older migration, and the check below would find it.
        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(owner));

        Assert.Contains("can neither SET ROLE", refused.MessageText, StringComparison.Ordinal);
        Assert.Contains("WITH SET TRUE, INHERIT FALSE", refused.Hint, StringComparison.Ordinal);
        Assert.Empty(await StringsAsync(server.Admin, """
            SELECT p.oid::regprocedure::text FROM pg_proc p
            WHERE p.prosecdef AND p.pronamespace::regnamespace::text IN ('audit', 'sales', 'inventory', 'payments')
            """));

        // What docs/self-hosting.md tells the operator to run.
        await ExecuteAsync(server.Root, $"GRANT {Sweeper}, {Maintainer} TO erpcore_owner WITH SET TRUE, INHERIT FALSE");

        await MigrateAsync(owner);

        await AssertCustodyAsync(server, owner);
    }

    private const string ForgetRepair =
        "DELETE FROM public.__ef_history_audit WHERE migration_id = '20261215090000_EnforceAuditFunctionCustody'";

    /// <summary>The state an earlier release left behind for such an owner: EXECUTE for PUBLIC only, then the repair not yet run.</summary>
    private static async Task OpenAsEarlierReleasesLeftItAsync(Server server) =>
        await ExecuteAsync(server.Admin, $"""
            SET ROLE {Maintainer};
            {string.Join('\n', AuditFunctions.Select(function => $"GRANT EXECUTE ON FUNCTION {function} TO PUBLIC;"))}
            {string.Join('\n', AuditFunctions[..4].Select(function => $"REVOKE ALL ON FUNCTION {function} FROM erpcore_owner;"))}
            RESET ROLE;
            {ForgetRepair};
            """);

    private static Task CreateCustodiansAsync(Server server) =>
        ExecuteAsync(server.Root, $"""
            CREATE ROLE {Sweeper} NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEDB NOCREATEROLE;
            CREATE ROLE {Maintainer} NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEDB NOCREATEROLE;
            """);

    private static async Task AssertCustodyAsync(Server server, string owner)
    {
        foreach (var function in AuditFunctions)
        {
            Assert.False(await BoolAsync(server.App, $"SELECT has_function_privilege('{function}', 'EXECUTE')"), function);
            Assert.False(
                await BoolAsync(server.Admin, $"SELECT has_function_privilege('public', '{function}', 'EXECUTE')"),
                function);
        }

        foreach (var function in AuditFunctions[..4])
        {
            Assert.True(
                await BoolAsync(server.Admin, $"""
                    SELECT EXISTS (SELECT FROM pg_proc p, aclexplode(p.proacl) a
                                   WHERE p.oid = '{function}'::regprocedure AND a.grantee = 'erpcore_owner'::regrole
                                     AND a.privilege_type = 'EXECUTE')
                    """),
                function);
            Assert.True(await BoolAsync(owner, $"SELECT has_function_privilege('{function}', 'EXECUTE')"), function);
        }

        foreach (var function in Sweeps)
        {
            Assert.True(await BoolAsync(server.App, $"SELECT has_function_privilege('{function}', 'EXECUTE')"), function);
            Assert.False(
                await BoolAsync(server.Admin, $"SELECT has_function_privilege('public', '{function}', 'EXECUTE')"),
                function);
        }

        var appFails = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(server.App, "SELECT * FROM audit.purge_before(now(), 'x', 'x', true, 1, NULL, 'x', 'x')"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, appFails.SqlState);
    }

    private static async Task MigrateAsync(string owner)
    {
        var builder = new NpgsqlConnectionStringBuilder(owner);
        var runtime = new NpgsqlConnectionStringBuilder(owner)
        {
            Username = PostgresFixture.AppRole,
            Password = PostgresFixture.AppPassword,
        };
        var configuration = PostgresFixture.CreateConfiguration(runtime.ConnectionString, builder.ConnectionString, null);
        var services = new ServiceCollection();
        foreach (var module in PostgresFixture.CreateModules())
        {
            module.Register(services, configuration);
        }

        await using var provider = services.BuildServiceProvider();
        await DatabaseMigrator.MigrateAllAsync(provider, configuration, Ct);
    }

    private static async Task<Server> StartAsync()
    {
        var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync(Ct);
        var server = new Server(container);
        await ExecuteAsync(server.Root, $"""
            CREATE ROLE {PostgresFixture.AppRole} WITH LOGIN PASSWORD '{PostgresFixture.AppPassword}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
            """);
        return server;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<bool> BoolAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return (bool)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<List<string>> StringsAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var values = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private sealed class Server(PostgreSqlContainer container) : IAsyncDisposable
    {
        private const string Database = "erpcore";

        /// <summary>Superuser, on the maintenance database.</summary>
        public string Root { get; } = new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Pooling = false }
            .ConnectionString;

        /// <summary>Superuser, on the ERP database once it exists.</summary>
        public string Admin => On(Root, Database, null, null);

        public string App => On(Root, Database, PostgresFixture.AppRole, PostgresFixture.AppPassword);

        /// <summary>The login that owns the ERP database, set up as deploy/postgres/init/01-roles.sql sets up the app role.</summary>
        public async Task<string> OwnerAsync(string name, string attributes)
        {
            await ExecuteAsync(Root, $"CREATE ROLE {name} LOGIN PASSWORD '{Password}' NOSUPERUSER BYPASSRLS {attributes}");
            await ExecuteAsync(Root, $"CREATE DATABASE {Database} OWNER {name}");
            await ExecuteAsync(Admin, $"""
                GRANT CONNECT ON DATABASE {Database} TO {PostgresFixture.AppRole};
                CREATE SCHEMA wolverine AUTHORIZATION {PostgresFixture.AppRole};
                """);
            return On(Root, Database, name, Password);
        }

        public ValueTask DisposeAsync() => container.DisposeAsync();

        private static string On(string root, string database, string? username, string? password)
        {
            var builder = new NpgsqlConnectionStringBuilder(root) { Database = database };
            if (username is not null)
            {
                builder.Username = username;
                builder.Password = password;
            }

            return builder.ConnectionString;
        }
    }
}
