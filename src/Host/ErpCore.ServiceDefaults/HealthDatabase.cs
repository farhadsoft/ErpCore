using Npgsql;

namespace ErpCore.ServiceDefaults;

/// <summary>
/// The database reads of <c>/health</c>. After a restart of the database the pool still hands out connections that are dead, and a check
/// that got one would call a working app unhealthy. So a lost connection is tried once more on a new one, outside the pool; a database
/// that is really down fails that too.
/// </summary>
internal static class HealthDatabase
{
    public static async Task<object?> ScalarAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadAsync(connectionString, sql, cancellationToken);
        }
        catch (NpgsqlException exception) when (IsConnectionLost(exception) && !cancellationToken.IsCancellationRequested)
        {
            var fresh = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };
            return await ReadAsync(fresh.ConnectionString, sql, cancellationToken);
        }
    }

    /// <summary>The connection is gone or the server is closing it (57P01 to 57P03, class 08). An answer that only takes long is not.</summary>
    private static bool IsConnectionLost(NpgsqlException exception) =>
        exception is PostgresException answered
            ? answered.SqlState is "57P01" or "57P02" or "57P03" || answered.SqlState.StartsWith("08", StringComparison.Ordinal)
            : exception.InnerException is not TimeoutException;

    private static async Task<object?> ReadAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}
