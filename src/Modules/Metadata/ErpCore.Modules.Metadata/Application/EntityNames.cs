using System.Text.RegularExpressions;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// The entity names metadata accepts: a base definition that ships with the product, or a company's own entity, whose name always
/// starts <c>x_</c>. The prefix is what keeps a company's entity from ever colliding with a future base definition.
/// </summary>
internal static partial class EntityNames
{
    public static bool IsCustom(string name) => Custom().IsMatch(name);

    /// <summary>A base definition or a well-formed company entity: the only names a definition may be read or changed under.</summary>
    public static bool IsKnown(string name) => BaseDefinitions.Exists(name) || IsCustom(name);

    [GeneratedRegex("^x_[a-z0-9]+(?:_[a-z0-9]+)*$")]
    private static partial Regex Custom();
}
