using System.Globalization;

namespace ErpCore.SharedKernel;

/// <summary>One month of the calendar, as a request names it: <c>yyyy-MM</c>.</summary>
public readonly record struct CalendarMonth(DateOnly First)
{
    public const string Format = "yyyy-MM";

    /// <summary>What to tell a caller whose text is not a month.</summary>
    public const string Expected = "A month is written yyyy-MM, for example 2026-12.";

    public DateOnly Last => new(First.Year, First.Month, DateTime.DaysInMonth(First.Year, First.Month));

    /// <summary>The month <paramref name="text"/> names, or the one of <paramref name="today"/> without a text; null when it names none.</summary>
    public static CalendarMonth? Read(string? text, DateOnly today) =>
        string.IsNullOrEmpty(text)
            ? new CalendarMonth(new DateOnly(today.Year, today.Month, 1))
            : DateOnly.TryParseExact(text, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var first)
                ? new CalendarMonth(first)
                : null;

    public override string ToString() => First.ToString(Format, CultureInfo.InvariantCulture);
}
