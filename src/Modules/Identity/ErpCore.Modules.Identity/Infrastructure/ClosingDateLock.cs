using System.Data.Common;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// <see cref="IClosingDateLock"/> on the caller's connection. <c>identity.tenants</c> has no row-level security, so the company comes from the
/// request's <see cref="ITenantContext"/> and never from the caller. The date comes from the locking statement itself: under READ COMMITTED a
/// statement that waited for the row returns its new version, which an earlier or a second read need not. The gate of
/// <see cref="CompanyRowLock"/> comes first, so a closing that waits for the documents in flight is not overtaken by later ones.
/// </summary>
internal sealed class ClosingDateLock(ITenantContext tenant) : IClosingDateLock
{
    private const string LockSql = "SELECT closed_until FROM identity.tenants WHERE id = @id FOR SHARE";

    public Task<LockedClosingDate> LockAsync(DbTransaction transaction, CancellationToken cancellationToken) =>
        LockAsync(CompanyRowLock.SharedGateSql, transaction, cancellationToken);

    public Task<LockedClosingDate> LockExclusiveAsync(DbTransaction transaction, CancellationToken cancellationToken) =>
        LockAsync(CompanyRowLock.ExclusiveGateSql, transaction, cancellationToken);

    private async Task<LockedClosingDate> LockAsync(string gateSql, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var company = tenant.Current ?? throw new InvalidOperationException("The closing date belongs to a company, and none is set.");
        var connection = transaction.Connection
            ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction));

        // Two statements: the row's statement must begin after the gate is granted, or it would look at the company as it was before the wait.
        await using (var gate = Command(connection, transaction, gateSql, company))
        {
            _ = await gate.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = Command(connection, transaction, LockSql, company);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The current company does not exist.");
        }

        return new LockedClosingDate(
            await reader.IsDBNullAsync(0, cancellationToken) ? null : await reader.GetFieldValueAsync<DateOnly>(0, cancellationToken));
    }

    private static DbCommand Command(DbConnection connection, DbTransaction transaction, string sql, TenantId company)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        var id = command.CreateParameter();
        id.ParameterName = "id";
        id.Value = company.Value;
        command.Parameters.Add(id);
        return command;
    }
}
