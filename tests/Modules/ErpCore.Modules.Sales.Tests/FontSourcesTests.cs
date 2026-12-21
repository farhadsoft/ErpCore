using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>
/// The invoice's only typeface is embedded, because the runtime image has none. This test ties the bytes to the provenance file:
/// a font replaced without updating <c>SOURCES.md</c> fails, and so does a hash that no longer matches.
/// </summary>
public sealed class FontSourcesTests
{
    private static readonly Regex Row = new(@"^\|\s*(\S+)\s*\|\s*([0-9a-f]{64})\s*\|$", RegexOptions.Multiline);

    [Fact]
    public void Every_embedded_font_matches_its_hash_in_SOURCES_md()
    {
        var assembly = typeof(SalesModule).Assembly;
        var names = assembly.GetManifestResourceNames();
        var sources = Encoding.UTF8.GetString(Read(assembly, Single(names, "SOURCES.md")));

        var rows = Row.Matches(sources);
        Assert.Equal(3, rows.Count);
        foreach (Match row in rows)
        {
            var file = row.Groups[1].Value;
            var expected = row.Groups[2].Value;
            Assert.Equal(expected, Convert.ToHexStringLower(SHA256.HashData(Read(assembly, Single(names, file)))));
        }
    }

    private static string Single(IReadOnlyList<string> names, string file)
    {
        var matches = names.Where(name => name.EndsWith("." + file, StringComparison.Ordinal)).ToList();
        Assert.Single(matches);
        return matches[0];
    }

    private static byte[] Read(Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"No embedded resource named {resource}.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
