using Npgsql;

namespace ErpCore.IntegrationTests;

public sealed class RuntimeRoleTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string RoleQuery =
        "SELECT current_user::text, rolsuper, rolbypassrls FROM pg_roles WHERE rolname = current_user";

    [Fact]
    public async Task Runtime_connection_is_neither_superuser_nor_rls_bypassing()
    {
        var (user, superuser, bypassRls) = await ReadRoleAsync(postgres.AppConnectionString);

        Assert.Equal(PostgresFixture.AppRole, user);
        Assert.False(superuser);
        Assert.False(bypassRls);
    }

    internal static async Task<(string User, bool Superuser, bool BypassRls)> ReadRoleAsync(string connectionString)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(RoleQuery, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2));
    }
}
