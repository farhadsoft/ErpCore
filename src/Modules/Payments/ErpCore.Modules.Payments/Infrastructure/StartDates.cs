using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The start dates as every money row is checked with them. A shop's cash follows the date of its own opening; the bank, the cards and the
/// cash of no shop follow the company's date. The answer holds only after the company's closing date lock was taken: a date is set and an
/// opening is written under that lock held alone.
/// </summary>
internal sealed class StartDates(PaymentsDbContext db, IMoneyStartQuery company)
{
    /// <summary>Why a row of this method and till cannot carry <paramref name="date"/>, or null. <paramref name="field"/> as in the closed period's check.</summary>
    public async Task<Error?> RefusalAsync(string method, Guid? till, DateOnly date, string? field, CancellationToken cancellationToken)
    {
        var ofTill = method == PaymentMethods.Cash && till is not null;
        var start = ofTill ? await TillStartAsync(till!.Value, cancellationToken) : await company.CompanyStartAsync(cancellationToken);
        if (start is not { } first || date >= first)
        {
            return null;
        }

        var message = ofTill
            ? $"This till starts on {first:yyyy-MM-dd}: choose that day or a later one."
            : $"The company's records start on {first:yyyy-MM-dd}: choose that day or a later one.";
        return new Error(
            MoneyStart.Code,
            message,
            field is null ? null : new Dictionary<string, IReadOnlyList<string>> { [field] = [message] },
            new Dictionary<string, object?> { ["startDate"] = first.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) });
    }

    /// <summary>The date of the till's opening that stands, or null: the till has not started.</summary>
    private async Task<DateOnly?> TillStartAsync(Guid till, CancellationToken cancellationToken) =>
        await db.StandingOpenings()
            .Where(row => row.Method == PaymentMethods.Cash && row.WarehouseId == till)
            .Select(row => (DateOnly?)row.Date)
            .SingleOrDefaultAsync(cancellationToken);
}
