using System.Diagnostics;
using System.Net.Sockets;
using ErpCore.Infrastructure.Configuration;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// Refuses to serve outside Development with a database login that can step around what protects the data (GH #79): the owner's
/// connection string in the app's own settings, or a runtime role that row-level security does not filter or that is a member of such
/// a role, or one that owns tables row-level security or the ledger's triggers protect and could switch either off. The shipped
/// compose file never does any of these; a compose file of the operator's own can.
/// </summary>
public static class RuntimeRoleCheck
{
    private const string Help = "See docs/self-hosting.md#database-roles-and-connection-strings";

    // Docker restarts containers after a reboot in no order, so the server may come up after the app does.
    private static readonly TimeSpan DefaultWaitForServer = TimeSpan.FromMinutes(1);

    public static async Task EnsureAsync(
        IConfiguration configuration,
        TimeSpan? waitForServer = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(configuration.GetConnectionString(ConnectionStringNames.Migrations)))
        {
            throw new ConfigurationErrorException(
                "ConnectionStrings:erpcore_migrations is set on the running app, which must not hold the database owner's login: "
                + $"give it to the --migrate step only. {Help}");
        }

        // A missing runtime string is reported by whatever needs the database; there is no role to look at here.
        var connectionString = configuration.GetConnectionString(ConnectionStringNames.Runtime);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        var (bypassesRls, ownsProtected) = await LookAtRoleAsync(connectionString, waitForServer ?? DefaultWaitForServer, cancellationToken);

        if (bypassesRls)
        {
            throw new ConfigurationErrorException(
                "ConnectionStrings:erpcore signs in as a superuser or a BYPASSRLS role, or a member of one, so row-level security "
                + $"would not apply: use erpcore_app. {Help}");
        }

        if (ownsProtected)
        {
            throw new ConfigurationErrorException(
                "ConnectionStrings:erpcore signs in as a role that owns company tables or ledger tables, or is a member of their "
                + $"owner, so it could switch off row-level security or the triggers that protect posted entries: use erpcore_app. {Help}");
        }
    }

    private static async Task<(bool BypassesRls, bool OwnsProtected)> LookAtRoleAsync(
        string connectionString,
        TimeSpan waitForServer,
        CancellationToken cancellationToken)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                // Not pooled: one query, and the connection is gone before the host builds its own pools.
                await using var connection = new NpgsqlConnection(
                    new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
                await connection.OpenAsync(cancellationToken);
                await using var command = new NpgsqlCommand(
                    """
                    SELECT EXISTS (SELECT 1 FROM pg_roles r
                                   WHERE (r.rolsuper OR r.rolbypassrls) AND pg_has_role(session_user, r.oid, 'MEMBER')),
                           EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                                   WHERE (c.relrowsecurity OR n.nspname = 'ledger') AND c.relkind IN ('r', 'p')
                                     AND pg_has_role(session_user, c.relowner, 'MEMBER'))
                    """,
                    connection);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                await reader.ReadAsync(cancellationToken);
                return (reader.GetBoolean(0), reader.GetBoolean(1));
            }
            catch (ArgumentException)
            {
                // The driver's message quotes the word it could not read, which can be a piece of a password holding ';', so
                // neither the message nor the exception goes on.
                throw new ConfigurationErrorException($"ConnectionStrings:erpcore is not a valid connection string. {Help}");
            }
            catch (Exception exception) when (exception is NpgsqlException or SocketException)
            {
                // A server that is not up yet is waited for; a wrong password is not.
                var comingUp = exception is SocketException or NpgsqlException { IsTransient: true };
                if (!comingUp || waited.Elapsed >= waitForServer)
                {
                    // Fails closed: a role that could not be looked at is not served with. The message of a failed login or an
                    // unreachable server names the host or the user, never the password.
                    throw new ConfigurationErrorException($"The database role could not be checked: {exception.Message}", exception);
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }
    }
}
