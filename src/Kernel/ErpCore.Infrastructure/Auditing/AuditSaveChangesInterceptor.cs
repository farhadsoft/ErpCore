using System.Diagnostics;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Infrastructure.Auditing;

/// <summary>
/// Records every change a module context saves: <see cref="SavingChanges"/> collects the records (the only moment EF still knows the old
/// values), <see cref="SavedChanges"/> hands them to every registered <see cref="IAuditSink"/>, and a failed save drops them. The actor
/// comes from <see cref="ITenantContext.UserId"/>, the correlation id from the current trace.
/// </summary>
public sealed class AuditSaveChangesInterceptor(ITenantContext tenantContext, IClock clock, IServiceProvider services)
    : SaveChangesInterceptor
{
    private List<AuditRecord>? _pending;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        _pending = Collect(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        _pending = Collect(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        await WriteAsync(eventData.Context, cancellationToken).ConfigureAwait(false);
        return await base.SavedChangesAsync(eventData, result, cancellationToken).ConfigureAwait(false);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        WriteAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
        return base.SavedChanges(eventData, result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        _pending = null;
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        _pending = null;
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private List<AuditRecord> Collect(DbContext? context) =>
        context is null
            ? []
            : AuditCapture.Collect(
                [.. context.ChangeTracker.Entries()],
                tenantContext.UserId,
                clock.UtcNow,
                Activity.Current?.TraceId.ToString());

    private async Task WriteAsync(DbContext? context, CancellationToken cancellationToken)
    {
        var records = _pending;
        _pending = null;
        if (records is not { Count: > 0 } || context is null)
        {
            return;
        }

        foreach (var sink in services.GetServices<IAuditSink>())
        {
            await sink.WriteAsync(records, context, cancellationToken).ConfigureAwait(false);
        }
    }
}
