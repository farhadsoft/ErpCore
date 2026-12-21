using System.Text.RegularExpressions;

namespace ErpCore.Modules.Ai.Application;

/// <summary>
/// The admin's UI language as the request names it (start note A). It goes into the prompt unmasked, so only the shape
/// of a language tag passes (the one <see cref="PatchCompiler"/> accepts in a label, at most <see cref="MaxLength"/> characters);
/// anything else, a sentence included, becomes <see cref="Default"/>.
/// </summary>
internal static partial class AdministratorLanguage
{
    public const string Default = "en";

    public const int MaxLength = 12;

    public static string Normalize(string? requested) =>
        requested is { Length: > 0 and <= MaxLength } && Tag().IsMatch(requested) ? requested : Default;

    [GeneratedRegex("^[a-z]{2,3}(-[A-Za-z0-9]+)*$")]
    private static partial Regex Tag();
}
