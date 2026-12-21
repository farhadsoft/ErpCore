using System.Data;
using System.Data.Common;
using ErpCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// Publishes the current tenant and user to PostgreSQL as the session settings <c>app.tenant_id</c> and <c>app.user_id</c>, which
/// the row-level security policies read. The settings are session-level so that reads outside a transaction see them too; they
/// are cleared again before the connection returns to the pool, so a pooled connection never carries the previous tenant or user.
/// </summary>
public sealed class TenantConnectionInterceptor(ITenantContext tenantContext) : DbConnectionInterceptor
{
    private const string SetSessionSql = "SELECT set_config('app.tenant_id', @t, false), set_config('app.user_id', @u, false)";

    private string CurrentTenant => tenantContext.Current?.Value.ToString() ?? string.Empty;

    private string CurrentUser => tenantContext.UserId?.ToString() ?? string.Empty;

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
        SetSession(connection, CurrentTenant, CurrentUser);

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default) =>
        await SetSessionAsync(connection, CurrentTenant, CurrentUser, cancellationToken).ConfigureAwait(false);

    public override InterceptionResult ConnectionClosing(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        if (connection.State == ConnectionState.Open)
        {
            SetSession(connection, string.Empty, string.Empty);
        }

        return result;
    }

    public override async ValueTask<InterceptionResult> ConnectionClosingAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        if (connection.State == ConnectionState.Open)
        {
            await SetSessionAsync(connection, string.Empty, string.Empty, CancellationToken.None).ConfigureAwait(false);
        }

        return result;
    }

    private static void SetSession(DbConnection connection, string tenant, string user)
    {
        using var command = CreateCommand(connection, tenant, user);
        command.ExecuteNonQuery();
    }

    private static async Task SetSessionAsync(DbConnection connection, string tenant, string user, CancellationToken cancellationToken)
    {
        await using var command = CreateCommand(connection, tenant, user);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static DbCommand CreateCommand(DbConnection connection, string tenant, string user)
    {
        var command = connection.CreateCommand();
        command.CommandText = SetSessionSql;
        AddParameter(command, "t", tenant);
        AddParameter(command, "u", user);
        return command;
    }

    private static void AddParameter(DbCommand command, string name, string value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
