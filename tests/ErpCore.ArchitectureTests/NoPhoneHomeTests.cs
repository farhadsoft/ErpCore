using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// The installation contacts nobody on its own (GH #756, Security's phone-home check N-1). Every absolute URL in production C# is
/// on a strict allow-list that says why it is not an outbound call, and the OTLP exporter, the one built-in way data can leave the
/// server, is added only inside the branch that runs when the operator sets <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>.
/// </summary>
public sealed partial class NoPhoneHomeTests
{
    private const string ServiceDefaults = "Host/ErpCore.ServiceDefaults/Extensions.cs";
    private const string OtlpGuard = """if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))""";

    /// <summary>File (relative to <c>src</c>) and the exact URL it may hold, compared whole (so <c>http://localhost.example</c> is not <c>http://localhost</c>); one reason each.</summary>
    private static readonly (string File, string Url)[] AllowedUrls =
    [
        // The container health check calls the app itself on its own port.
        ("Host/ErpCore.Api/Program.cs", "http://localhost:8080/alive"),
        // Doc comment: the demo cookie jar behaves like a browser on loopback; the demo seeder calls only the app's own back-channel.
        ("Host/ErpCore.Api/Demo/DemoCookieJar.cs", "http://localhost"),
        // Default of the BFF back-channel to the app's own OpenID endpoints when Identity:Bff:BackchannelBaseUrl is unset.
        ("Host/ErpCore.Api/Bff/BffAuthentication.cs", "http://localhost:8080"),
        // Redirect URI of the Vite dev server, registered for Development only; a browser redirect, not a server call.
        ("Modules/Identity/ErpCore.Modules.Identity/Infrastructure/OpenIddictClientSeeder.cs", "http://localhost:5173"),
        // The $schema identifier of a generated JSON Schema; it names the dialect and is never fetched.
        ("Modules/Metadata/ErpCore.Modules.Metadata/Application/RecordSchemaBuilder.cs", "https://json-schema.org/draft/2020-12/schema"),
        // Example origin in the text of a configuration error and a doc comment (example.com is reserved, RFC 2606).
        ("Kernel/ErpCore.Infrastructure/Hosting/PublicOrigin.cs", "https://erp.example.com"),
        // Development default of the public origin: the app's own address.
        ("Kernel/ErpCore.Infrastructure/Hosting/PublicOrigin.cs", "http://localhost:8080"),
        // The XML namespaces of an .xlsx file written row by row; names inside the file, never fetched.
        ("Kernel/ErpCore.Infrastructure/Export/XlsxRowWriter.cs", "http://schemas.openxmlformats.org/spreadsheetml/2006/main"),
        ("Kernel/ErpCore.Infrastructure/Export/XlsxRowWriter.cs", "http://schemas.openxmlformats.org/package/2006/relationships"),
        ("Kernel/ErpCore.Infrastructure/Export/XlsxRowWriter.cs", "http://schemas.openxmlformats.org/package/2006/content-types"),
        ("Kernel/ErpCore.Infrastructure/Export/XlsxRowWriter.cs", "http://schemas.openxmlformats.org/officeDocument/2006/relationships"),
    ];

    [GeneratedRegex("""https?://[^\s"'`<>(){}\\]*""")]
    private static partial Regex AbsoluteUrl();

    [GeneratedRegex("""OtlpExporter""")]
    private static partial Regex OtlpExporter();

    [Fact]
    public void Every_absolute_url_in_production_source_is_on_the_allow_list()
    {
        var found = SourceFiles()
            .SelectMany(file => AbsoluteUrl().Matches(file.Text).Select(match => (file.Path, Url: match.Value.TrimEnd('.', ',', ':', ';'))))
            .ToList();

        var unexpected = found
            .Where(url => !AllowedUrls.Any(allowed => allowed.File == url.Path && allowed.Url == url.Url))
            .Select(url => $"{url.Path}: {url.Url}")
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.True(unexpected.Count == 0, $"Absolute URL not on the allow-list: {string.Join("; ", unexpected)}");

        // An entry nobody uses any more is removed, so the list stays a description of what is there.
        var stale = AllowedUrls
            .Where(allowed => !found.Any(url => url.Path == allowed.File && url.Url == allowed.Url))
            .Select(allowed => $"{allowed.File}: {allowed.Url}")
            .ToList();
        Assert.True(stale.Count == 0, $"Allow-list entry matches nothing: {string.Join("; ", stale)}");
    }

    [Fact]
    public void The_otlp_exporter_is_added_only_inside_the_OTEL_EXPORTER_OTLP_ENDPOINT_branch()
    {
        var files = SourceFiles();
        var elsewhere = files
            .Where(file => file.Path != ServiceDefaults && OtlpExporter().IsMatch(file.Text))
            .Select(file => file.Path)
            .ToList();
        Assert.True(elsewhere.Count == 0, $"An OTLP exporter is named outside {ServiceDefaults}: {string.Join(", ", elsewhere)}");

        var text = files.Single(file => file.Path == ServiceDefaults).Text;
        var guard = text.IndexOf(OtlpGuard, StringComparison.Ordinal);
        Assert.True(guard >= 0, $"{ServiceDefaults} no longer has the branch {OtlpGuard}");
        var (start, end) = Block(text, text.IndexOf('{', guard));

        var exporters = OtlpExporter().Matches(text).Select(match => match.Index).ToList();
        Assert.NotEmpty(exporters);
        var outside = exporters.Where(index => index < start || index > end).Select(index => LineOf(text, index)).ToList();
        Assert.True(outside.Count == 0, $"An OTLP exporter is added outside the OTEL_EXPORTER_OTLP_ENDPOINT branch, line(s) {string.Join(", ", outside)}");
    }

    private static List<(string Path, string Text)> SourceFiles()
    {
        var source = Path.Combine(Repo.Root, "src");
        var separator = Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
                && !file.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
                && !file.Contains($"{separator}node_modules{separator}", StringComparison.Ordinal))
            .Select(file => (Path.GetRelativePath(source, file).Replace(separator, '/'), File.ReadAllText(file)))
            .ToList();
        Assert.True(files.Count > 100, $"Expected the source tree under {source}, found {files.Count} files.");
        return files;
    }

    /// <summary>The braces that open at <paramref name="open"/> and close it.</summary>
    private static (int Start, int End) Block(string text, int open)
    {
        Assert.True(open >= 0, "The OTEL_EXPORTER_OTLP_ENDPOINT branch has no block.");
        var depth = 0;
        for (var index = open; index < text.Length; index++)
        {
            depth += text[index] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return (open, index);
            }
        }

        throw new InvalidOperationException("The OTEL_EXPORTER_OTLP_ENDPOINT branch is not closed.");
    }

    private static int LineOf(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;
}
