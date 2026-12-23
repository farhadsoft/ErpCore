using System.Reflection;
using PdfSharp.Fonts;

namespace ErpCore.Modules.Sales.Infrastructure.Pdf;

/// <summary>
/// The process's only font resolver: two embedded Liberation Sans faces, so a container without system fonts still renders every
/// Polish, Ukrainian and Azerbaijani letter. PDFsharp keeps one resolver per process and refuses a second, hence the guarded set.
/// The family name of the request is ignored on purpose: there is exactly one typeface, and a missing one must throw instead of
/// silently falling back to a face the image may not carry.
/// </summary>
internal sealed class EmbeddedFontResolver : IFontResolver
{
    internal const string FamilyName = "Liberation Sans";

    private const string RegularFace = "LiberationSans-Regular";

    private const string BoldFace = "LiberationSans-Bold";

    private static readonly Assembly Assembly = typeof(EmbeddedFontResolver).Assembly;

    private static readonly Lock Registering = new();

    private static bool _registered;

    /// <summary>Installs the resolver once per process; setting <see cref="GlobalFontSettings.FontResolver"/> twice throws.</summary>
    public static void Register()
    {
        // A second caller waits here until the resolver is installed, not merely claimed (GH #903).
        lock (Registering)
        {
            if (!_registered)
            {
                GlobalFontSettings.FontResolver = new EmbeddedFontResolver();
                _registered = true;
            }
        }
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
        new(bold ? BoldFace : RegularFace, mustSimulateBold: false, mustSimulateItalic: italic);

    public byte[]? GetFont(string faceName) => faceName switch
    {
        RegularFace => Read("LiberationSans-Regular.ttf"),
        BoldFace => Read("LiberationSans-Bold.ttf"),
        _ => null,
    };

    private static byte[] Read(string fileName)
    {
        var resource = Array.Find(Assembly.GetManifestResourceNames(), name =>
                           name.EndsWith("." + fileName, StringComparison.Ordinal))
                       ?? throw new InvalidOperationException(
                           $"The embedded font {fileName} is missing from {Assembly.GetName().Name}.");
        using var stream = Assembly.GetManifestResourceStream(resource)!;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
