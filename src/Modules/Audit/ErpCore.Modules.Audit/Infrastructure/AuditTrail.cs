using System.Diagnostics;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Audit.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Audit.Infrastructure;

/// <summary>
/// The audit trail's writes without a change of their own: an export of company data, and the security events of a session
/// They join no other context's transaction; each row is its own save, and a failure to write it is a failure of the
/// action it records.
/// </summary>
internal sealed class AuditTrail(AuditDbContext db, TenantContext tenant, IClock clock) : IAuditTrail
{
    public async Task RecordAsync(string entityType, string action, string details, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            throw new InvalidOperationException("An audit row belongs to a company.");
        }

        await RecordAsync(entityType, action, details, tenant.UserId, tenantId, cancellationToken);
    }

    public async Task RecordAsync(string entityType, string action, string details, Guid? actorUserId, TenantId? company, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityType);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        var entityId = Guid.CreateVersion7().ToString();
        var correlationId = Activity.Current?.TraceId.ToString();
        if (company is null)
        {
            db.GlobalEntries.Add(new GlobalAuditEntry(entityType, entityId, action, details, actorUserId, entityTenantId: null, clock.UtcNow, correlationId));
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        // The company's policy reads app.tenant_id. The connection publishes the request's company when it opens, but this write may
        // name another company, or reuse a connection that is already open (an audit sink lends this context its caller's connection).
        // So the write runs in its own transaction and sets the company for that transaction only (set_config local): it applies to this
        // insert whether the connection was open or not, and reverts at commit. TenantContext is switched too, so a connection that does
        // open here publishes the same company, and restored afterwards for the rest of the request.
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("A security event is its own save; it joins no other transaction.");
        }

        var previous = tenant.Current;
        tenant.Current = company;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.ExecuteSqlAsync($"SELECT set_config('app.tenant_id', {company.Value.ToString()}, true)", cancellationToken);
            db.Entries.Add(new AuditEntry(company.Value, entityType, entityId, action, details, actorUserId, clock.UtcNow, correlationId));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            tenant.Current = previous;
        }
    }
}
