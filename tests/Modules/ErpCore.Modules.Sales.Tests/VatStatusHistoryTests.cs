using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>
/// <see cref="VatStatusHistory.IsPayerOn"/>: the latest row dated on or before the date decides, ties go to the latest
/// recorded, and a company with no row is a VAT payer.
/// </summary>
public sealed class VatStatusHistoryTests
{
    private static readonly TenantId Tenant = TenantId.New();

    private static readonly DateTimeOffset Morning = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void No_rows_means_payer() =>
        Assert.True(VatStatusHistory.IsPayerOn([], new DateOnly(2026, 6, 1)));

    [Fact]
    public void The_status_on_a_date_is_the_latest_row_on_or_before_it()
    {
        var rows = new[]
        {
            Row(new DateOnly(2026, 1, 1), isVatPayer: false),
            Row(new DateOnly(2026, 6, 1), isVatPayer: true),
        };

        Assert.False(VatStatusHistory.IsPayerOn(rows, new DateOnly(2026, 3, 15)));
        Assert.True(VatStatusHistory.IsPayerOn(rows, new DateOnly(2026, 6, 1)));
        Assert.True(VatStatusHistory.IsPayerOn(rows, new DateOnly(2026, 9, 1)));
    }

    [Fact]
    public void A_row_dated_after_the_date_does_not_apply() =>
        Assert.True(VatStatusHistory.IsPayerOn([Row(new DateOnly(2026, 6, 1), isVatPayer: false)], new DateOnly(2026, 5, 31)));

    [Fact]
    public void Two_rows_on_one_date_resolve_to_the_latest_recorded()
    {
        var date = new DateOnly(2026, 6, 1);

        // Two version-7 ids made in the same millisecond come out in random order, so force the earlier-recorded row to hold the
        // higher id: only the recorded-at tie-break can then pick the corrected row.
        VatStatus corrected, first;
        do
        {
            corrected = Row(date, isVatPayer: true, Morning.AddHours(2));
            first = Row(date, isVatPayer: false, Morning);
        }
        while (first.Id.CompareTo(corrected.Id) < 0);

        Assert.True(VatStatusHistory.IsPayerOn([corrected, first], date));
        Assert.True(VatStatusHistory.IsPayerOn([first, corrected], date));
    }

    private static VatStatus Row(DateOnly effectiveFrom, bool isVatPayer, DateTimeOffset? recordedAt = null) =>
        VatStatus.Create(Tenant, effectiveFrom, isVatPayer, recordedAt ?? Morning, recordedBy: null);
}
