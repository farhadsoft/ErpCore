using System.Xml.Linq;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// Third-party licences that the project depends on deliberately. PDFsharp 6.2.4 is MIT; 6.5 moved to AGPL, which an AGPLv3 + plugin
/// exception product can still ship, but only as a reviewed decision — not by a version range drifting on restore. ClosedXML is MIT by
/// its nuspec's licence expression, and its successor's licence has to be read the same way before a bump.
/// </summary>
public sealed class ThirdPartyPinTests
{
    [Fact]
    public void PDFsharp_stays_on_the_pinned_MIT_version()
    {
        var props = XDocument.Load(Path.Combine(Repo.Root, "Directory.Packages.props"));

        var version = props.Descendants("PackageVersion")
            .Single(element => (string?) element.Attribute("Include") == "PDFsharp-MigraDoc")
            .Attribute("Version");

        Assert.Equal("6.2.4", version?.Value);
    }

    [Fact]
    public void ClosedXML_stays_on_the_pinned_MIT_version()
    {
        var props = XDocument.Load(Path.Combine(Repo.Root, "Directory.Packages.props"));

        var version = props.Descendants("PackageVersion")
            .Single(element => (string?) element.Attribute("Include") == "ClosedXML")
            .Attribute("Version");

        Assert.Equal("0.105.1", version?.Value);
    }
}
