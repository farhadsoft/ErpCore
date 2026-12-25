using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Tests;

/// <summary>
/// The merge of a company's VAT settings into the legal rates of its country (ADR-0009): every legal row stays, a rate with no row is
/// offered and not the default, and a switched-off rate is flagged, never dropped, so a document that carries it still prices.
/// </summary>
public sealed class VatRateSettingsTests
{
    private static readonly DateOnly Today = new(2026, 12, 11);
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
    private static readonly TenantId Tenant = TenantId.New();

    [Theory]
    [InlineData("AZ")]
    [InlineData("PL")]
    [InlineData("UA")]
    [InlineData("DE")]
    public void A_company_with_no_rows_gets_todays_policy(string country)
    {
        var legal = VatRates.For(country, Today);

        var merged = VatRateSettings.Merge(legal, []);

        Assert.Equal(legal.Select(rate => rate.Code), merged.Select(rate => rate.Code));
        Assert.Equal(legal.Select(rate => rate.Percent), merged.Select(rate => rate.Percent));
        Assert.Equal(legal.Select(rate => rate.Category), merged.Select(rate => rate.Category));
        Assert.Equal(legal.Select(rate => rate.Label), merged.Select(rate => rate.Label));
        Assert.Equal(legal.Select(rate => rate.ValidFrom), merged.Select(rate => rate.ValidFrom));
        Assert.Equal(legal.Select(rate => rate.ValidTo), merged.Select(rate => rate.ValidTo));
        Assert.All(merged, rate => Assert.True(rate.IsEnabled, $"{country} {rate.Code} should be offered"));
        Assert.All(merged, rate => Assert.False(rate.IsDefault, $"{country} {rate.Code} should not be the default"));
    }

    [Fact]
    public void A_switched_off_rate_stays_in_the_policy_flagged()
    {
        var merged = VatRateSettings.Merge(VatRates.For("AZ", Today), [Setting("0", isEnabled: false)]);

        Assert.Equal(["18", "0", "zw", "np"], merged.Select(rate => rate.Code));
        var zero = merged.Single(rate => rate.Code == "0");
        Assert.False(zero.IsEnabled);
        Assert.Equal(VatRates.Find("AZ", "0", Today)!.Label, zero.Label);
        Assert.All(merged.Where(rate => rate.Code != "0"), rate => Assert.True(rate.IsEnabled));
    }

    [Fact]
    public void A_default_row_marks_only_that_rate_as_the_default()
    {
        var merged = VatRateSettings.Merge(
            VatRates.For("AZ", Today),
            [Setting("18", isEnabled: true, isDefault: true), Setting("np", isEnabled: true)]);

        Assert.Equal(["18"], merged.Where(rate => rate.IsDefault).Select(rate => rate.Code));
        Assert.All(merged, rate => Assert.True(rate.IsEnabled));
    }

    [Fact]
    public void A_row_for_a_code_that_is_not_a_legal_rate_is_ignored()
    {
        var legal = VatRates.For("AZ", Today);

        var merged = VatRateSettings.Merge(legal, [Setting("23", isEnabled: false)]);

        Assert.Equal(legal.Select(rate => rate.Code), merged.Select(rate => rate.Code));
        Assert.All(merged, rate => Assert.True(rate.IsEnabled));
    }

    [Fact]
    public void The_settings_never_change_a_rates_percent_or_category()
    {
        var legal = VatRates.For("PL", Today);

        var merged = VatRateSettings.Merge(
            legal,
            [Setting("23", isEnabled: false), Setting("zw", isEnabled: true, isDefault: true)]);

        Assert.Equal(
            legal.Select(rate => (rate.Code, rate.Percent, rate.Category)),
            merged.Select(rate => (rate.Code, rate.Percent, rate.Category)));
    }

    [Fact]
    public void A_non_payers_default_is_not_subject_and_offered_whatever_the_settings_say()
    {
        var merged = VatRateSettings.Merge(
            VatRates.For("AZ", Today),
            [Setting("18", isEnabled: true, isDefault: true), Setting("np", isEnabled: false)],
            Today,
            lastNonPayerDay: Today,
            "Asia/Baku");

        var standard = Assert.Single(merged, rate => rate.IsDefault);
        Assert.Equal(("np", true), (standard.Code, standard.IsEnabled));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    public void A_payers_default_counts_only_when_chosen_after_its_last_non_payer_day(int lastNonPayerDay, bool counts)
    {
        // The setting is written on Today; the company is asked about two days later.
        var merged = VatRateSettings.Merge(
            VatRates.For("AZ", Today),
            [Setting("18", isEnabled: true, isDefault: true)],
            Today.AddDays(2),
            Today.AddDays(lastNonPayerDay),
            "Asia/Baku");

        Assert.Equal(counts ? ["18"] : Array.Empty<string>(), merged.Where(rate => rate.IsDefault).Select(rate => rate.Code));
    }

    [Fact]
    public void A_non_payer_in_a_country_without_a_not_subject_rate_keeps_its_settings()
    {
        var merged = VatRateSettings.Merge(
            VatRates.For("DE", Today), [Setting("19", isEnabled: true, isDefault: true)], Today, lastNonPayerDay: Today, "Europe/Berlin");

        Assert.Equal(["19"], merged.Where(rate => rate.IsDefault).Select(rate => rate.Code));
    }

    private static VatRateSetting Setting(string code, bool isEnabled, bool isDefault = false) =>
        VatRateSetting.Create(Tenant, code, isEnabled, isDefault, Now);
}
