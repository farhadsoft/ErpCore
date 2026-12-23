using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Numbering.Domain;

/// <summary>
/// The code format one company chose for one catalog. A company without a row uses the default of the module that owns the catalog. A row
/// is switched off with <see cref="Enabled"/>, never deleted, and every change is audited because it is saved through EF Core.
/// </summary>
internal sealed class SeriesFormat : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private SeriesFormat()
    {
        Code = string.Empty;
        Prefix = string.Empty;
    }

    public SeriesFormat(TenantId tenantId, string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        Id = SeriesFormatId.New();
        TenantId = tenantId;
        Code = code;
        Prefix = string.Empty;
    }

    public SeriesFormatId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Code { get; private set; }

    public string Prefix { get; private set; }

    public int Digits { get; private set; }

    public bool YearPart { get; private set; }

    public long StartValue { get; private set; }

    public bool Enabled { get; private set; }

    /// <summary>Optimistic concurrency token; the first saved format has version 1.</summary>
    public int Version { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    /// <summary>Takes validated values (<see cref="CodeFormatRules"/>) and moves the version on.</summary>
    public void Change(string prefix, int digits, bool yearPart, long startValue, bool enabled, DateTimeOffset now, Guid? userId)
    {
        Prefix = prefix;
        Digits = digits;
        YearPart = yearPart;
        StartValue = startValue;
        Enabled = enabled;
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
    }
}
