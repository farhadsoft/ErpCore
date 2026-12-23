using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Numbering.Domain;

/// <summary>
/// The counter behind one numbered document type for one tenant and year, for example <c>FV</c> in 2026 giving <c>FV/2026/0001</c>.
/// <see cref="LastValue"/> only ever changes through <c>NumberSeriesService</c>, which increments it with a single locking UPDATE
/// inside the caller's transaction; the domain never sets it. A catalog code series without a year part counts in year 0
/// (<c>CodeSeriesService</c>).
/// </summary>
internal sealed class NumberSeries : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private NumberSeries()
    {
        Code = string.Empty;
        Prefix = string.Empty;
    }

    public NumberSeries(TenantId tenantId, string code, string prefix, int year)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);

        Id = NumberSeriesId.New();
        TenantId = tenantId;
        Code = code;
        Prefix = prefix;
        Year = year;
    }

    public NumberSeriesId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Code { get; private set; }

    public string Prefix { get; private set; }

    public int Year { get; private set; }

    public long LastValue { get; private set; }
}
