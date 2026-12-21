using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests;

internal static class TestDatabase
{
    /// <summary>
    /// A <c>pg_locks</c> condition for locks in the current database only. The view shows the whole server, and test classes run
    /// side by side, each in a database of its own; advisory locks with equal keys in two databases are different locks.
    /// </summary>
    public const string InThisDatabase = "database = (SELECT oid FROM pg_database WHERE datname = current_database())";

    /// <summary>Seeds a number series through the owner connection, which is a superuser, so row-level security does not apply.</summary>
    public static async Task SeedSeriesAsync(
        string migrationsConnectionString,
        TenantId tenant,
        string code,
        int year,
        long lastValue,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(migrationsConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO numbering.number_series (id, tenant_id, code, prefix, year, last_value)
            VALUES (@id, @tenant, @code, @code, @year, @lastValue)
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("code", code);
        command.Parameters.AddWithValue("year", year);
        command.Parameters.AddWithValue("lastValue", lastValue);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Opens a runtime-role (<c>erpcore_app</c>) connection and publishes the tenant, and the user when there is one, the way
    /// TenantConnectionInterceptor does.
    /// </summary>
    public static async Task<NpgsqlConnection> OpenAppConnectionAsync(
        string appConnectionString,
        TenantId? tenant,
        CancellationToken cancellationToken,
        Guid? userId = null)
    {
        var connection = new NpgsqlConnection(appConnectionString);
        await connection.OpenAsync(cancellationToken);
        if (tenant is not null)
        {
            await using var command = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, false)", connection);
            command.Parameters.AddWithValue("tenant", tenant.Value.Value.ToString());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        if (userId is not null)
        {
            await using var command = new NpgsqlCommand("SELECT set_config('app.user_id', @user, false)", connection);
            command.Parameters.AddWithValue("user", userId.Value.ToString());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return connection;
    }

    /// <summary>Opens an owner connection (a superuser, so row-level security does not apply): for DDL, seeding and checks.</summary>
    public static async Task<NpgsqlConnection> OpenOwnerConnectionAsync(string migrationsConnectionString, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(migrationsConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    public static async Task<int> ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The value of a <c>SELECT count(*)</c>.</summary>
    public static async Task<long> CountAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>The first column of every row, as text, in the order the query returns them.</summary>
    public static async Task<List<string>> StringsAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var values = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetValue(0).ToString()!);
        }

        return values;
    }

    public static async Task<long> CountSeriesAsync(NpgsqlConnection connection, string code, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT count(*) FROM numbering.number_series WHERE code = @code", connection);
        command.Parameters.AddWithValue("code", code);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
