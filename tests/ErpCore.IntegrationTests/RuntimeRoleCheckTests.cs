using System.Diagnostics;
using ErpCore.Infrastructure.Configuration;
using ErpCore.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace ErpCore.IntegrationTests;

/// <summary>What the app refuses to start with outside Development (GH #79).</summary>
public sealed class RuntimeRoleCheckTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Password = "role_check_test";

    private const string PasswordTail = "zq7f3a";

    private const string Unreadable = "Host=db;Username=erpcore_app;Password=ab;" + PasswordTail + "=1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_runtime_role_of_the_shipped_setup_is_accepted() =>
        await RuntimeRoleCheck.EnsureAsync(Settings(postgres.AppConnectionString), cancellationToken: Ct);

    [Fact]
    public async Task The_owner_connection_string_on_the_app_is_refused()
    {
        var refusal = await RefusalAsync(Settings(postgres.AppConnectionString, postgres.MigrationsConnectionString));

        Assert.StartsWith("ConnectionStrings:erpcore_migrations is set on the running app", refusal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SUPERUSER")]
    [InlineData("NOSUPERUSER BYPASSRLS")]
    public async Task A_role_row_level_security_does_not_filter_is_refused(string attributes)
    {
        await using var role = await CreateRoleAsync(attributes);

        var refusal = await RefusalAsync(Settings(role.ConnectionString));

        Assert.Contains("superuser or a BYPASSRLS role", refusal, StringComparison.Ordinal);
    }

    /// <summary>A role it could SET ROLE to counts, inherited or not (ERPCO-915).</summary>
    [Theory]
    [InlineData("SUPERUSER")]
    [InlineData("NOSUPERUSER BYPASSRLS")]
    public async Task A_member_of_a_role_row_level_security_does_not_filter_is_refused(string attributes)
    {
        await using var role = await CreateRoleAsync("NOSUPERUSER NOBYPASSRLS NOINHERIT");
        await using var group = await CreateRoleAsync(attributes);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"GRANT {group.Name} TO {role.Name}", Ct);

        var refusal = await RefusalAsync(Settings(role.ConnectionString));

        Assert.Contains("superuser or a BYPASSRLS role", refusal, StringComparison.Ordinal);
    }

    /// <summary>The login is what counts: a role= setting is undone with RESET ROLE.</summary>
    [Fact]
    public async Task A_superuser_login_that_sets_another_role_is_refused()
    {
        await using var role = await CreateRoleAsync("NOSUPERUSER NOBYPASSRLS");
        var login = new NpgsqlConnectionStringBuilder(postgres.MigrationsConnectionString) { Options = $"-c role={role.Name}" };

        var refusal = await RefusalAsync(Settings(login.ConnectionString));

        Assert.Contains("superuser or a BYPASSRLS role", refusal, StringComparison.Ordinal);
    }

    /// <summary>
    /// Ownership of one ledger table or one table under row-level security (ERPCO-915), directly or through a membership it need not
    /// inherit, is enough.
    /// </summary>
    [Theory]
    [InlineData("ledger", false)]
    [InlineData("ledger", true)]
    [InlineData("sales", false)]
    [InlineData("sales", true)]
    public async Task A_role_that_owns_a_protected_table_is_refused(string schema, bool throughMembership)
    {
        await using var role = await CreateRoleAsync("NOSUPERUSER NOBYPASSRLS NOINHERIT");
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var table = (await TestDatabase.StringsAsync(
            owner, $"SELECT tablename FROM pg_tables WHERE schemaname = '{schema}' AND rowsecurity ORDER BY tablename LIMIT 1", Ct)).Single();
        var holder = role.Name;
        await using var group = throughMembership ? await CreateRoleAsync("NOSUPERUSER NOBYPASSRLS") : null;
        if (group is not null)
        {
            holder = group.Name;
            await TestDatabase.ExecuteAsync(owner, $"GRANT {group.Name} TO {role.Name}", Ct);
        }

        var before = (await TestDatabase.StringsAsync(
            owner, $"SELECT tableowner FROM pg_tables WHERE schemaname = '{schema}' AND tablename = '{table}'", Ct)).Single();
        await TestDatabase.ExecuteAsync(owner, $"ALTER TABLE {schema}.\"{table}\" OWNER TO {holder}", Ct);
        try
        {
            var refusal = await RefusalAsync(Settings(role.ConnectionString));

            Assert.Contains("owns company tables or ledger tables", refusal, StringComparison.Ordinal);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, $"ALTER TABLE {schema}.\"{table}\" OWNER TO \"{before}\"", Ct);
        }
    }

    [Fact]
    public async Task A_role_that_cannot_be_looked_at_is_refused_without_its_password()
    {
        var wrong = new NpgsqlConnectionStringBuilder(postgres.AppConnectionString) { Password = "not-the-password-7f3a" };

        var refusal = await RefusalAsync(Settings(wrong.ConnectionString));

        Assert.StartsWith("The database role could not be checked:", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("not-the-password-7f3a", refusal, StringComparison.Ordinal);
    }

    /// <summary>A password holding ';' and not quoted: what follows it reads as a setting of its own.</summary>
    [Fact]
    public async Task A_string_the_driver_cannot_read_is_refused_without_a_word_of_it()
    {
        var refusal = await Assert.ThrowsAsync<ConfigurationErrorException>(
            () => RuntimeRoleCheck.EnsureAsync(Settings(Unreadable), cancellationToken: Ct));

        Assert.StartsWith("ConnectionStrings:erpcore is not a valid connection string.", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(PasswordTail, refusal.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Nothing the host does before the check may print the word either.</summary>
    [Fact]
    public async Task The_host_prints_no_word_of_a_string_the_driver_cannot_read()
    {
        var (errors, output, exit) = await RunHostAsync(Unreadable, migrations: string.Empty);

        Assert.Contains("connection string is not valid", Assert.Single(errors), StringComparison.Ordinal);
        Assert.Equal(1, exit);
        Assert.DoesNotContain(PasswordTail, string.Join('\n', errors) + output, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The one-shot migrator reads the owner's string; its refusal goes to the log.</summary>
    [Fact]
    public async Task The_migrator_prints_no_word_of_an_owner_string_the_driver_cannot_read()
    {
        var (errors, output, exit) = await RunHostAsync(postgres.AppConnectionString, Unreadable, "--migrate");

        Assert.Contains("ConnectionStrings:erpcore_migrations", output, StringComparison.Ordinal);
        Assert.Equal(1, exit);
        Assert.DoesNotContain(PasswordTail, string.Join('\n', errors) + output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_server_that_stays_down_is_waited_for_and_then_refused()
    {
        var down = new NpgsqlConnectionStringBuilder(postgres.AppConnectionString) { Host = "127.0.0.1", Port = 1 };
        var waited = Stopwatch.StartNew();

        var refusal = await Assert.ThrowsAsync<ConfigurationErrorException>(
            () => RuntimeRoleCheck.EnsureAsync(Settings(down.ConnectionString), TimeSpan.FromSeconds(2), Ct));

        Assert.StartsWith("The database role could not be checked:", refusal.Message, StringComparison.Ordinal);
        Assert.True(waited.Elapsed >= TimeSpan.FromSeconds(2), $"Gave up after {waited.Elapsed}.");
    }

    /// <summary>The real program: one line on standard error and exit 1, before anything listens.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_host_exits_with_one_line_in_Production(bool ownerString)
    {
        var (errors, output, exit) = await RunHostAsync(
            ownerString ? postgres.AppConnectionString : postgres.MigrationsConnectionString,
            ownerString ? postgres.MigrationsConnectionString : string.Empty);

        var line = Assert.Single(errors);
        Assert.Contains(ownerString ? "is set on the running app" : "superuser or a BYPASSRLS role", line, StringComparison.Ordinal);
        Assert.Equal(1, exit);
        Assert.DoesNotContain("Now listening", output, StringComparison.Ordinal);
    }

    private static async Task<(string[] Errors, string Output, int Exit)> RunHostAsync(
        string runtime,
        string migrations,
        params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "ErpCore.Api.dll"));
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        start.Environment["Plugins__Path"] = Api.ApiFactory.EmptyPluginsDirectory();
        start.Environment["ConnectionStrings__erpcore"] = runtime;
        start.Environment["ConnectionStrings__erpcore_migrations"] = migrations;

        using var process = Process.Start(start)!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromMinutes(1));
        try
        {
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);

            return ((await error).Split('\n', StringSplitOptions.RemoveEmptyEntries), await output, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    private static IConfiguration Settings(string runtime, string? migrations = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{ConnectionStringNames.Runtime}"] = runtime,
                [$"ConnectionStrings:{ConnectionStringNames.Migrations}"] = migrations,
            })
            .Build();

    private static async Task<string> RefusalAsync(IConfiguration configuration) =>
        (await Assert.ThrowsAsync<ConfigurationErrorException>(() => RuntimeRoleCheck.EnsureAsync(configuration, cancellationToken: Ct))).Message;

    // Roles belong to the whole server, which test classes share: each gets a name of its own and is dropped again.
    private async Task<Role> CreateRoleAsync(string attributes)
    {
        var name = $"role_check_{Guid.NewGuid():N}";
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"CREATE ROLE {name} LOGIN PASSWORD '{Password}' {attributes}", Ct);
        var database = new NpgsqlConnectionStringBuilder(postgres.AppConnectionString).Database;
        await TestDatabase.ExecuteAsync(owner, $"GRANT CONNECT ON DATABASE \"{database}\" TO {name}", Ct);
        var connectionString = new NpgsqlConnectionStringBuilder(postgres.AppConnectionString) { Username = name, Password = Password };
        return new Role(name, connectionString.ConnectionString, postgres.MigrationsConnectionString);
    }

    private sealed class Role(string name, string connectionString, string ownerConnectionString) : IAsyncDisposable
    {
        public string Name { get; } = name;

        public string ConnectionString { get; } = connectionString;

        public async ValueTask DisposeAsync()
        {
            await using var owner = await TestDatabase.OpenOwnerConnectionAsync(ownerConnectionString, CancellationToken.None);
            await TestDatabase.ExecuteAsync(owner, $"DROP OWNED BY {Name}; DROP ROLE {Name}", CancellationToken.None);
        }
    }
}
