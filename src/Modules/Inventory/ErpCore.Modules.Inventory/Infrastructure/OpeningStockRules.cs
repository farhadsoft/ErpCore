using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>When a company can enter opening stock at all, typed or from a file: its date, its country and its chart of accounts.</summary>
internal static class OpeningStockRules
{
    /// <summary>The earliest date opening stock can carry; a year typed wrong is refused instead of posted.</summary>
    private static readonly DateOnly Earliest = new(2000, 1, 1);

    /// <summary>The countries whose chart template has the opening-balance account.</summary>
    private static readonly string[] Countries = ["AZ", "UA"];

    /// <summary>The date the stock is dated, or the first refusal.</summary>
    public static async Task<Result<DateOnly>> CheckAsync(
        DateOnly? asOf,
        ITenantProfileQuery profiles,
        IOpeningStockReadiness ledger,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<DateOnly>(new Error("inventory.tenant_required", "Stock is posted inside a company."));
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        if (asOf > today)
        {
            // The file means the start of its date, so the evening before is too early to load it.
            const string early = "This is the shop's first day: load the file on that day.";
            return Result.Failure<DateOnly>(new Error(
                "inventory.opening_date_future",
                early,
                new Dictionary<string, IReadOnlyList<string>> { ["/asOf"] = [early] }));
        }

        if (asOf is not { } date || date < Earliest)
        {
            const string message = "asOf is a date from 2000-01-01 to today.";
            return Result.Failure<DateOnly>(new Error(
                "inventory.request_invalid",
                message,
                new Dictionary<string, IReadOnlyList<string>> { ["/asOf"] = [message] }));
        }

        if (!Countries.Contains(profile.CountryCode, StringComparer.Ordinal))
        {
            return Result.Failure<DateOnly>(new Error(
                "inventory.opening_country_unsupported",
                "Opening stock can be entered by a company in Azerbaijan or Ukraine."));
        }

        var chart = await ledger.CheckAsync(cancellationToken);
        return chart.IsFailure
            ? Result.Failure<DateOnly>(new Error("inventory.opening_chart_unready", chart.Error!.Message))
            : Result.Success(date);
    }
}
