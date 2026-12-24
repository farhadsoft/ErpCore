using ErpCore.SharedKernel;
using Microsoft.Net.Http.Headers;

namespace ErpCore.Infrastructure.Import;

/// <summary>An uploaded file: the body of the request is the file itself.</summary>
public static class ImportUpload
{
    public static Error TypeUnsupported { get; } = new(
        "metadata.import_type_unsupported",
        "Send the file itself as the body, with the content type of an XLSX or a CSV file.");

    /// <summary>Whether the body is a CSV file or an XLSX one; null for any other content type.</summary>
    public static bool? IsCsv(string? contentType) =>
        !MediaTypeHeaderValue.TryParse(contentType, out var type) ? null
            : type.MediaType.Equals(ImportFormats.CsvContentType, StringComparison.OrdinalIgnoreCase) ? true
            : type.MediaType.Equals(ImportFormats.XlsxContentType, StringComparison.OrdinalIgnoreCase) ? false
            : null;

    /// <summary>
    /// The whole body in memory, or null when it is over the cap. The caller counts for itself: a body need not declare its size, and the
    /// server's own cap is not there under every server.
    /// </summary>
    public static async Task<byte[]?> ReadAsync(Stream body, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        using var content = new MemoryStream();
        var buffer = new byte[81_920];
        int read;
        while ((read = await body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (content.Length + read > maxBytes)
            {
                return null;
            }

            content.Write(buffer, 0, read);
        }

        return content.ToArray();
    }
}
