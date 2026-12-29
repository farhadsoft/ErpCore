using Microsoft.Extensions.Logging;
using Npgsql;

namespace ErpCore.Api;

/// <summary>Source-generated log messages for the composition root.</summary>
internal static partial class Log
{
    // A start-up failure keeps its reason, because the operator needs it (a role that row-level security filters, a missing grant).
    // The JSON log writes an exception without its message, so the reason is part of the line itself. A database error's message can
    // quote the values of a row (a unique or check violation), so for one only its code and the table and constraint it names are
    // written. The server's own refusals keep their message, and so does a RAISE EXCEPTION of our own SQL (P0001, what no database
    // rule raises): it says what the operator has to do, and its hint, when it has one, how. A detail is never written.
    [LoggerMessage(Level = LogLevel.Error, Message = "Migrations failed: {Reason}")]
    private static partial void MigrationsFailed(this ILogger logger, Exception exception, string reason);

    public static void MigrationsFailed(this ILogger logger, Exception exception) =>
        logger.MigrationsFailed(exception, MigrationsFailureReason(exception));

    [LoggerMessage(Level = LogLevel.Error, Message = "{Argument} failed and changed nothing.")]
    public static partial void OwnerCommandFailed(this ILogger logger, Exception exception, string argument);

    internal static string MigrationsFailureReason(Exception exception) => exception switch
    {
        PostgresException { SqlState: PostgresErrorCodes.RaiseException } refusal =>
            $"SQLSTATE {refusal.SqlState}: {refusal.MessageText}{(refusal.Hint is null ? "" : $" Hint: {refusal.Hint}")}",
        PostgresException database =>
            $"SQLSTATE {database.SqlState}, table {database.TableName ?? "-"}, constraint {database.ConstraintName ?? "-"}",
        _ => exception.Message,
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Public origin: {Origin}")]
    public static partial void PublicOrigin(this ILogger logger, Uri origin);

    [LoggerMessage(Level = LogLevel.Error, Message = "The logout audit row of user {UserId} could not be written; the session ends anyway")]
    public static partial void LogoutAuditFailed(this ILogger logger, Exception exception, Guid? userId);
}
