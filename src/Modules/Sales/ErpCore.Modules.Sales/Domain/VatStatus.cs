using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Domain;

internal readonly record struct VatStatusId(Guid Value) : IStronglyTypedId, IComparable<VatStatusId>
{
    public static VatStatusId New() => new(Guid.CreateVersion7());

    public int CompareTo(VatStatusId other) => Value.CompareTo(other.Value);
}

/// <summary>
/// One recorded change of the company's VAT status: from <see cref="EffectiveFrom"/> on, the company is, or is not, a VAT
/// payer. Rows are never changed or deleted (<c>TablePrivileges.AppendOnly</c> and <c>RlsSql.PreventMutation</c>): a correction is a
/// new row, and of two rows for one date the one recorded later wins. With no row at all the company is a payer.
/// </summary>
internal sealed class VatStatus : ITenantOwned
{
    private VatStatus()
    {
    }

    public VatStatusId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    /// <summary>The first day the status applies to, by document date.</summary>
    public DateOnly EffectiveFrom { get; private set; }

    public bool IsVatPayer { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>The member who recorded it; null only when no user drove the write.</summary>
    public Guid? RecordedBy { get; private set; }

    public static VatStatus Create(
        TenantId tenantId,
        DateOnly effectiveFrom,
        bool isVatPayer,
        DateTimeOffset recordedAt,
        Guid? recordedBy) =>
        new()
        {
            Id = VatStatusId.New(),
            TenantId = tenantId,
            EffectiveFrom = effectiveFrom,
            IsVatPayer = isVatPayer,
            RecordedAt = recordedAt,
            RecordedBy = recordedBy,
        };
}
