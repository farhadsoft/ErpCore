using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// Whether the stock report starts from the kept balances, decided here and nowhere else: only while the company's last comparison
/// found them equal to the movements. In every other case (different, not compared yet, could not be compared) it adds up the
/// movements, slower and always right. One instance serves one request and asks once, so a request never mixes the two.
/// </summary>
internal sealed class KeptBalances(ITenantContext tenant, StockBalancesStatus status, IClock clock)
{
    private bool? _clean;

    /// <summary>The state a part of a balance is in when a movement names none.</summary>
    public StockStateId NewState => StockStateId.BuiltInNew(
        tenant.Current ?? throw new InvalidOperationException("Stock is read inside a company."));

    /// <summary>
    /// Whether the stock on <paramref name="asOf"/> is read from the balances. Further back than a year more movements would have to be
    /// taken off than there are to add up. That is about speed only, so the UTC day is good enough.
    /// </summary>
    public bool Reach(DateOnly asOf) =>
        (_clean ??= tenant.Current is { } company && status.IsClean(company))
        && asOf >= CompanyTime.Today(clock.UtcNow, "UTC").AddYears(-1);
}
