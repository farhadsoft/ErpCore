using System.Buffers.Binary;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Application;

/// <summary>
/// Proves an uploaded logo by its signature, never by the content type the request claims, and drops the metadata a document
/// does not need: text and EXIF in a PNG, EXIF/XMP/ICC and comments in a JPEG. Kept chunks are copied whole, so every CRC stays
/// valid. Anything malformed is refused instead of repaired. The pixel size is read from the header (PNG <c>IHDR</c>, JPEG <c>SOF</c>)
/// before anything decodes the image: a small file can declare a bitmap that takes hundreds of megabytes to draw into a PDF.
/// </summary>
internal static class LogoSanitizer
{
    /// <summary>The widest and tallest logo, in pixels. A 4 cm logo printed at 300 dpi needs about 470.</summary>
    public const int MaxSide = 2000;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// The bytes to store, their content type and the file extension the signature proved. A GIF, a WebP or a truncated image
    /// is <c>identity.logo_format</c>; a side over <see cref="MaxSide"/> pixels is <c>identity.logo_dimensions</c>.
    /// </summary>
    public static Result<(byte[] Bytes, string ContentType, string Extension)> Sanitize(ReadOnlySpan<byte> input)
    {
        if (input.StartsWith(PngSignature))
        {
            return Png(input);
        }

        return input.Length >= 3 && input[0] == 0xFF && input[1] == 0xD8 && input[2] == 0xFF
            ? Jpeg(input)
            : Format("The logo must be a PNG or a JPEG; the file's signature decides, not its name.");
    }

    private static Result<(byte[] Bytes, string ContentType, string Extension)> Png(ReadOnlySpan<byte> input)
    {
        var output = new List<byte>(input.Length);
        output.AddRange(input[..PngSignature.Length]);

        var offset = PngSignature.Length;
        var ended = false;
        while (offset < input.Length)
        {
            // A chunk is length (4) + type (4) + data (length) + CRC (4).
            if (input.Length - offset < 12)
            {
                return Format("The PNG ends inside a chunk header.");
            }

            var length = BinaryPrimitives.ReadUInt32BigEndian(input.Slice(offset, 4));
            var total = 12L + length;
            if (total > input.Length - offset)
            {
                return Format("The PNG ends inside a chunk.");
            }

            var type = input.Slice(offset + 4, 4);
            if (offset == PngSignature.Length)
            {
                // IHDR comes first and holds the size: width (4), height (4), bit depth, colour type, compression, filter, interlace.
                if (!type.SequenceEqual("IHDR"u8) || length != 13)
                {
                    return Format("The PNG does not start with its IHDR header.");
                }

                var header = input.Slice(offset + 8, 13);
                if (Dimensions(BinaryPrimitives.ReadUInt32BigEndian(header), BinaryPrimitives.ReadUInt32BigEndian(header[4..])) is { } refused)
                {
                    return refused;
                }
            }

            if (!IsPngMetadata(type))
            {
                output.AddRange(input.Slice(offset, (int) total));
            }

            offset += (int) total;
            if (type.SequenceEqual("IEND"u8))
            {
                ended = true;
                break;
            }
        }

        return ended
            ? Result.Success<(byte[], string, string)>((output.ToArray(), "image/png", "png"))
            : Format("The PNG has no IEND chunk.");
    }

    private static bool IsPngMetadata(ReadOnlySpan<byte> type) =>
        type.SequenceEqual("tEXt"u8)
        || type.SequenceEqual("zTXt"u8)
        || type.SequenceEqual("iTXt"u8)
        || type.SequenceEqual("eXIf"u8)
        || type.SequenceEqual("tIME"u8);

    private static Result<(byte[] Bytes, string ContentType, string Extension)> Jpeg(ReadOnlySpan<byte> input)
    {
        var output = new List<byte>(input.Length);
        output.AddRange(input[..2]);

        var offset = 2;
        var sized = false;
        while (offset < input.Length)
        {
            if (input[offset] != 0xFF)
            {
                return Format("The JPEG has a marker where a byte of data should be.");
            }

            // Fill bytes are allowed before a marker and carry no meaning.
            while (offset < input.Length && input[offset] == 0xFF)
            {
                offset++;
            }

            if (offset >= input.Length)
            {
                return Format("The JPEG ends before its end-of-image marker.");
            }

            var marker = input[offset++];
            if (marker == 0x00)
            {
                return Format("The JPEG has a stuffed byte outside its image data.");
            }

            if (marker == 0xD9)
            {
                output.Add(0xFF);
                output.Add(0xD9);
                return Result.Success<(byte[], string, string)>((output.ToArray(), "image/jpeg", "jpg"));
            }

            if (IsStandalone(marker))
            {
                output.Add(0xFF);
                output.Add(marker);
                continue;
            }

            if (offset + 2 > input.Length)
            {
                return Format("The JPEG ends inside a segment header.");
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(input.Slice(offset, 2));
            if (length < 2 || length > input.Length - offset)
            {
                return Format("The JPEG ends inside a segment.");
            }

            // APP1..APP15 carry EXIF, XMP and ICC; COM carries a comment. A logo needs none of them (and an ICC profile of a
            // logo is not worth the attack surface). APP0 stays: it is JFIF, part of the file's own identity.
            var metadata = (marker >= 0xE1 && marker <= 0xEF) || marker == 0xFE;
            if (!metadata)
            {
                output.Add(0xFF);
                output.Add(marker);
                output.AddRange(input.Slice(offset, length));
            }

            if (IsStartOfFrame(marker))
            {
                // SOFn: length (2), precision (1), height (2), width (2), components...
                if (length < 8)
                {
                    return Format("The JPEG frame header is too short.");
                }

                if (Dimensions(BinaryPrimitives.ReadUInt16BigEndian(input.Slice(offset + 5, 2)), BinaryPrimitives.ReadUInt16BigEndian(input.Slice(offset + 3, 2))) is { } refused)
                {
                    return refused;
                }

                sized = true;
            }

            offset += length;

            if (marker == 0xDA)
            {
                if (!sized)
                {
                    return Format("The JPEG has a scan before its frame header.");
                }

                // Entropy-coded data runs to the next marker. Inside it a 0xFF is followed by a stuffed 0x00, a restart marker or
                // fill bytes; anything else is the next marker, which the walk above reads (a progressive file has several scans).
                var scan = offset;
                while (offset + 1 < input.Length
                    && (input[offset] != 0xFF || input[offset + 1] is 0x00 or 0xFF or (>= 0xD0 and <= 0xD7)))
                {
                    offset++;
                }

                if (offset + 1 >= input.Length)
                {
                    return Format("The JPEG has no end-of-image marker.");
                }

                output.AddRange(input[scan..offset]);
            }
        }

        return Format("The JPEG has no end-of-image marker.");
    }

    /// <summary>SOF0..SOF15, except DHT (C4), JPG (C8) and DAC (CC), which share the range.</summary>
    private static bool IsStartOfFrame(byte marker) =>
        marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC;

    private static Result<(byte[] Bytes, string ContentType, string Extension)>? Dimensions(uint width, uint height) =>
        width == 0 || height == 0
            ? Format("The logo has no width or height.")
            : width > MaxSide || height > MaxSide
                ? Result.Failure<(byte[], string, string)>(new Error(
                    "identity.logo_dimensions",
                    $"The logo is {width} x {height} pixels; it may be at most {MaxSide} x {MaxSide}."))
                : null;

    private static bool IsStandalone(byte marker) =>
        marker == 0x01 || marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7);

    private static Result<(byte[] Bytes, string ContentType, string Extension)> Format(string message) =>
        Result.Failure<(byte[], string, string)>(new Error("identity.logo_format", message));
}
