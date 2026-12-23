namespace ErpCore.Modules.Numbering.Contracts;

/// <summary>
/// How the codes of one catalog look: <paramref name="Prefix"/> <c>P-</c> with 5 <paramref name="Digits"/> gives <c>P-00001</c>, and with
/// <paramref name="YearPart"/> <c>P-2026-00001</c>.
/// </summary>
/// <param name="Prefix">0 to 16 characters: letters and digits of any script and <c>- _ . /</c>, starting with a letter or a digit.</param>
/// <param name="Digits">The minimum width of the number, 1 to 9. A longer number grows; it never wraps.</param>
/// <param name="YearPart">Whether the four-digit year follows the prefix; the count then starts again every year.</param>
/// <param name="StartValue">The lowest number to give, 1 to 999999999. Raising it jumps the count; lowering it never reuses a number.</param>
/// <param name="Enabled">Whether an empty code gets one. Off means the code must be typed.</param>
/// <param name="Version">The version a change must name; 0 while the company uses the built-in default.</param>
public sealed record SeriesFormat(string Prefix, int Digits, bool YearPart, long StartValue, bool Enabled, int Version);
