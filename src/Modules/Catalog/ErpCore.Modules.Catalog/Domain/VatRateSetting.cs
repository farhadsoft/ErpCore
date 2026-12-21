using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>
/// A company's choice about one legal VAT rate of its country (ADR-0009): whether the company offers it for new products and whether
/// it is the default the product form preselects. The rate itself (percent, category, label, validity) stays law in
/// <see cref="VatRates"/>; a rate with no row is offered and is not the default, so a company that never opens its tax settings keeps
/// today's behaviour. Rows are keyed by the rate code, which relies on the company's country never changing.
/// </summary>
internal sealed class VatRateSetting : ITenantOwned
{
    private VatRateSetting()
    {
        RateCode = string.Empty;
    }

    public VatRateSettingId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string RateCode { get; private set; }

    public bool IsEnabled { get; private set; }

    public bool IsDefault { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static VatRateSetting Create(TenantId tenantId, string rateCode, bool isEnabled, bool isDefault, DateTimeOffset now) =>
        new()
        {
            Id = VatRateSettingId.New(),
            TenantId = tenantId,
            RateCode = rateCode,
            IsEnabled = isEnabled,
            IsDefault = isDefault,
            CreatedAt = now,
            UpdatedAt = now,
        };

    /// <summary>
    /// Replaces the company's choice for this rate. The caller enforces the rules (a default is offered, the default is never switched off,
    /// one rate stays offered) and clears the previous default in an earlier save of the same transaction.
    /// </summary>
    public void Set(bool isEnabled, bool isDefault, DateTimeOffset now)
    {
        IsEnabled = isEnabled;
        IsDefault = isDefault;
        UpdatedAt = now;
    }
}

/// <summary>Merges a company's settings into the legal rates of its country.</summary>
internal static class VatRateSettings
{
    /// <summary>
    /// Every legal rate, in the table's order, flagged with the company's choice. A switched-off rate stays in the list with
    /// <c>IsEnabled = false</c> and is never filtered out: Sales finds a line's rate by code in this list, so an old invoice, a draft
    /// or a credit note that carries the rate must still price. A row whose code is not a legal rate on the date is ignored.
    /// </summary>
    public static IReadOnlyList<VatRateDto> Merge(IReadOnlyList<VatRate> rates, IEnumerable<VatRateSetting> settings)
    {
        var byCode = settings.ToDictionary(setting => setting.RateCode, StringComparer.Ordinal);
        return
        [
            .. rates.Select(rate => byCode.TryGetValue(rate.Code, out var setting)
                ? ToDto(rate, setting.IsEnabled, setting.IsDefault)
                : ToDto(rate, isEnabled: true, isDefault: false)),
        ];
    }

    private static VatRateDto ToDto(VatRate rate, bool isEnabled, bool isDefault) =>
        new(rate.Code, rate.Percent, rate.Category, rate.Label, rate.ValidFrom, rate.ValidTo, isEnabled, isDefault);
}
