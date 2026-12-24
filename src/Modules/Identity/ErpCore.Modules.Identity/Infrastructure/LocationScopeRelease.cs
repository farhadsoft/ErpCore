namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Whether a member may be limited to locations (GH #620). The filters and screens arrive in later parts, so no release may limit
/// anyone yet: the API answers <c>identity.location_scope_not_available</c>. Deliberately bound to no configuration, so no setting of
/// a server switches it on; only a test sets it. The last part removes this type and the refusal together.
/// </summary>
internal sealed class LocationScopeRelease
{
    public bool Released { get; set; }
}
