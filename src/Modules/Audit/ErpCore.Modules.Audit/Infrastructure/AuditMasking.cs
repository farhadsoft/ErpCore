using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Audit.Application;
using ErpCore.Modules.Audit.Contracts;

namespace ErpCore.Modules.Audit.Infrastructure;

/// <summary>Applies the registered <see cref="AuditFieldMask"/>s to the rows one caller reads. No company or no user means no permission.</summary>
internal sealed class AuditMasking(IEnumerable<AuditFieldMask> masks, ITenantAccessResolver access, TenantContext tenant)
{
    public async Task<IReadOnlyList<AuditEntryView>> ApplyAsync(IReadOnlyList<AuditEntryView> entries, CancellationToken cancellationToken)
    {
        var types = entries.Select(entry => entry.EntityType).ToHashSet(StringComparer.Ordinal);
        var hidden = new List<AuditFieldMask>();
        foreach (var group in masks.Where(mask => types.Contains(mask.EntityType)).GroupBy(mask => mask.Permission, StringComparer.Ordinal))
        {
            if (!await AuthorizationSetup.HasPermissionAsync(access, tenant, group.Key, cancellationToken))
            {
                hidden.AddRange(group);
            }
        }

        return hidden.Count == 0 ? entries : [.. entries.Select(entry => Masked(entry, hidden))];
    }

    private static AuditEntryView Masked(AuditEntryView entry, List<AuditFieldMask> hidden)
    {
        var fields = hidden
            .Where(mask => mask.EntityType == entry.EntityType)
            .SelectMany(mask => mask.Fields)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return fields.Count == 0
            ? entry
            : entry with
            {
                // A row the reader could not split into fields may hold the value anywhere, so it is hidden whole.
                Changes = [.. entry.Changes.Select(change => fields.Contains(change.Field) || change.Field == AuditChangesReader.DetailsField
                    ? change with { Old = Hide(change.Old), New = Hide(change.New) }
                    : change)],
            };
    }

    private static string? Hide(string? value) => value is null ? null : AuditFieldMask.Hidden;
}
