using ErpCore.SharedKernel;

namespace ErpCore.Modules.Numbering.Contracts;

/// <summary>
/// The body of a format change, the same for every catalog: <c>{"prefix":"P-","digits":5,"yearPart":false,"startValue":1,"enabled":true,"version":0}</c>.
/// Every field is required, so a forgotten one never switches the codes off or drops the year.
/// </summary>
/// <param name="Version">The version the caller read; 0 while the company uses the built-in default.</param>
public sealed record SeriesFormatInput(string? Prefix, int? Digits, bool? YearPart, long? StartValue, bool? Enabled, int? Version)
{
    /// <summary>The format, or <c>numbering.format_incomplete</c> naming each missing field. The values are checked on saving.</summary>
    public Result<SeriesFormat> ToFormat()
    {
        if (Prefix is { } prefix && Digits is { } digits && YearPart is { } yearPart && StartValue is { } start && Enabled is { } enabled && Version is { } version)
        {
            return Result.Success(new SeriesFormat(prefix, digits, yearPart, start, enabled, version));
        }

        const string Message = "prefix, digits, yearPart, startValue, enabled and version are all required.";
        (string Field, bool Missing)[] fields =
        [
            ("/prefix", Prefix is null),
            ("/digits", Digits is null),
            ("/yearPart", YearPart is null),
            ("/startValue", StartValue is null),
            ("/enabled", Enabled is null),
            ("/version", Version is null),
        ];
        return Result.Failure<SeriesFormat>(new Error(
            "numbering.format_incomplete",
            Message,
            fields.Where(field => field.Missing).ToDictionary(field => field.Field, IReadOnlyList<string> (_) => [Message])));
    }
}
