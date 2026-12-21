using ErpCore.Api;
using Npgsql;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// The reason a failed migration run logs, without a database: a database error is named by its code, table and constraint, never by
/// its message, which can quote the values of a row; the server's own refusals keep their message.
/// </summary>
public sealed class MigrationsFailedLogTests
{
    [Fact]
    public void A_database_error_is_named_by_its_code_table_and_constraint_only()
    {
        var marker = RequestLogTests.Marker("row");
        var error = new PostgresException(
            $"duplicate key value violates unique constraint: Key (code)=({marker}) already exists",
            "ERROR",
            "ERROR",
            PostgresErrorCodes.UniqueViolation,
            detail: $"Key (code)=({marker}) already exists.",
            tableName: "accounts",
            constraintName: "ux_accounts_code");

        var reason = Log.MigrationsFailureReason(error);

        Assert.Equal("SQLSTATE 23505, table accounts, constraint ux_accounts_code", reason);
        Assert.DoesNotContain(marker, reason, StringComparison.Ordinal);
    }

    [Fact]
    public void The_servers_own_refusal_keeps_its_message()
    {
        var reason = Log.MigrationsFailureReason(
            new InvalidOperationException("ConnectionStrings:erpcore_migrations is required for migrations"));

        Assert.Equal("ConnectionStrings:erpcore_migrations is required for migrations", reason);
    }
}
