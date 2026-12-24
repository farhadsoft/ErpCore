using System.Globalization;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// The company's "closed until" date (GH #786): no document is dated on it or before it. Every module that writes a dated document checks
/// the document with this; the ledger's message handlers never do, so a posting retried later keeps the date it was accepted with.
/// </summary>
public static class ClosedPeriod
{
    /// <summary>The code of the refusal of a date inside the closed period.</summary>
    public const string Code = "identity.period_closed";

    /// <summary>Why <paramref name="date"/> cannot be used, or null when it is after the closed period or nothing is closed.</summary>
    /// <param name="date">The date of the document.</param>
    /// <param name="closing">The last closed day, read under the lock that keeps it true until the document commits.</param>
    /// <param name="field">The JSON pointer of the request's date, when the caller has one.</param>
    public static Error? Refusal(DateOnly date, LockedClosingDate closing, string? field = null)
    {
        if (closing.Until is not { } last || date > last)
        {
            return null;
        }

        var day = last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var message = $"The books are closed until {day}: choose a later date.";
        return new Error(
            Code,
            message,
            field is null ? null : new Dictionary<string, IReadOnlyList<string>> { [field] = [message] },
            new Dictionary<string, object?> { ["closedUntil"] = day });
    }
}
