namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// What stands for the number of an old advance that has none. It goes by the country of the company, never by the language of the user, as
/// in <see cref="OldDebtNumbers"/>: in another language the same advance would pass as a new one.
/// </summary>
internal static class OldAdvanceNumbers
{
    public static string WithoutNumberIn(string country) => country == "UA" ? "Старий аванс" : "Köhnə avans";
}
