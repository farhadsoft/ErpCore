using System.Buffers.Binary;
using System.Text;
using ErpCore.Modules.Identity.Application;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// The logo is accepted by signature and stripped of what a document never prints. Each case builds the smallest file that proves
/// one leg: a PNG chunk walk, a JPEG marker walk, a foreign signature, and a file that ends mid-chunk.
/// </summary>
public sealed class LogoSanitizerTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public void A_png_text_chunk_is_dropped_and_the_image_chunks_stay()
    {
        var input = Png(
            ("IHDR", Ihdr(1, 1)),
            ("tEXt", Encoding.ASCII.GetBytes("Author\0someone")),
            ("IDAT", [1, 2, 3]),
            ("IEND", []));

        var sanitized = LogoSanitizer.Sanitize(input);

        Assert.True(sanitized.IsSuccess, sanitized.Error?.Message);
        var bytes = sanitized.Value.Bytes;
        Assert.Equal("image/png", sanitized.Value.ContentType);
        Assert.Equal("png", sanitized.Value.Extension);
        Assert.Equal(PngSignature, bytes[..PngSignature.Length]);

        var text = Encoding.ASCII.GetString(bytes);
        Assert.DoesNotContain("tEXt", text);
        Assert.Contains("IHDR", text);
        Assert.Contains("IDAT", text);

        // The last chunk is IEND, copied whole: type and its four CRC bytes.
        Assert.Equal("IEND", Encoding.ASCII.GetString(bytes[^8..^4]));
    }

    [Fact]
    public void A_jpeg_exif_segment_is_dropped_and_the_scan_stays()
    {
        var input = Jpeg();

        var sanitized = LogoSanitizer.Sanitize(input);

        Assert.True(sanitized.IsSuccess, sanitized.Error?.Message);
        Assert.Equal("image/jpeg", sanitized.Value.ContentType);
        Assert.Equal("jpg", sanitized.Value.Extension);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, sanitized.Value.Bytes[..2]);

        // APP0 (E0) is JFIF and stays; APP1 (E1, EXIF) is gone; the scan data after SOS is untouched.
        Assert.Equal((byte) 0xE0, sanitized.Value.Bytes[3]);
        Assert.DoesNotContain((byte) 0xE1, Markers(sanitized.Value.Bytes));
        Assert.Contains((byte) 0xDA, Markers(sanitized.Value.Bytes));
        Assert.Equal(new byte[] { 0xFF, 0xD9 }, sanitized.Value.Bytes[^2..]);
    }

    [Fact]
    public void A_gif_renamed_to_png_is_refused_by_its_signature()
    {
        var gif = Encoding.ASCII.GetBytes("GIF89a this is not a png");

        var sanitized = LogoSanitizer.Sanitize(gif);

        Assert.True(sanitized.IsFailure);
        Assert.Equal("identity.logo_format", sanitized.Error!.Code);
    }

    [Fact]
    public void A_png_that_ends_inside_a_chunk_is_refused()
    {
        var truncated = Png(("IHDR", Ihdr(1, 1)))[..12];

        var sanitized = LogoSanitizer.Sanitize(truncated);

        Assert.True(sanitized.IsFailure);
        Assert.Equal("identity.logo_format", sanitized.Error!.Code);
    }

    [Theory]
    [InlineData(2000u, 2000u, true)]
    [InlineData(2001u, 10u, false)]
    [InlineData(10u, 2001u, false)]
    [InlineData(30000u, 30000u, false)]
    public void A_png_larger_than_the_cap_is_refused_before_it_is_decoded(uint width, uint height, bool accepted)
    {
        var sanitized = LogoSanitizer.Sanitize(Png(("IHDR", Ihdr(width, height)), ("IDAT", [1]), ("IEND", [])));

        Assert.Equal(accepted, sanitized.IsSuccess);
        if (!accepted)
        {
            Assert.Equal("identity.logo_dimensions", sanitized.Error!.Code);
        }
    }

    [Theory]
    [InlineData(2000, 2000, (byte) 0xC0, true)]
    [InlineData(2001, 10, (byte) 0xC0, false)]
    [InlineData(10, 2001, (byte) 0xC2, false)]
    [InlineData(65535, 65535, (byte) 0xC2, false)]
    public void A_jpeg_larger_than_the_cap_is_refused_before_it_is_decoded(int width, int height, byte frame, bool accepted)
    {
        var sanitized = LogoSanitizer.Sanitize(Jpeg(width, height, frame: frame));

        Assert.Equal(accepted, sanitized.IsSuccess);
        if (!accepted)
        {
            Assert.Equal("identity.logo_dimensions", sanitized.Error!.Code);
        }
    }

    [Fact]
    public void A_png_without_a_size_or_with_another_first_chunk_is_refused()
    {
        Assert.Equal("identity.logo_format", LogoSanitizer.Sanitize(Png(("IHDR", Ihdr(0, 10)), ("IEND", []))).Error!.Code);
        Assert.Equal("identity.logo_format", LogoSanitizer.Sanitize(Png(("IDAT", [1]), ("IHDR", Ihdr(1, 1)), ("IEND", []))).Error!.Code);
    }

    [Fact]
    public void A_jpeg_scan_before_its_frame_header_is_refused()
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };
        bytes.AddRange(Segment(0xDA, 0));
        bytes.AddRange([0xFF, 0xD9]);

        Assert.Equal("identity.logo_format", LogoSanitizer.Sanitize(bytes.ToArray()).Error!.Code);
    }

    [Fact]
    public void Bytes_after_the_jpeg_end_marker_are_dropped_and_the_scan_data_stays()
    {
        // Scan data with a stuffed 0xFF00, a restart marker and a fill byte, none of which ends the scan.
        byte[] scan = [0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD3, 0x56, 0xFF];
        var input = Jpeg(scan: scan, trailing: Encoding.ASCII.GetBytes("<?php appended ?>"));

        var sanitized = LogoSanitizer.Sanitize(input);

        Assert.True(sanitized.IsSuccess, sanitized.Error?.Message);
        var bytes = sanitized.Value.Bytes;
        Assert.Equal(new byte[] { 0xFF, 0xD9 }, bytes[^2..]);
        Assert.DoesNotContain("php", Encoding.ASCII.GetString(bytes));
        Assert.Equal([.. scan, 0xFF, 0xD9], bytes[^(scan.Length + 2)..]);
    }

    [Fact]
    public void A_jpeg_metadata_segment_between_progressive_scans_is_dropped()
    {
        var bytes = new List<byte>(Jpeg(scan: [0x01, 0x02])[..^2]);
        bytes.AddRange(Segment(0xE1, 6));
        bytes.AddRange(Segment(0xC4, 4));
        bytes.AddRange(Segment(0xDA, 0));
        bytes.AddRange([0x03, 0xFF, 0xD9]);

        var sanitized = LogoSanitizer.Sanitize(bytes.ToArray());

        Assert.True(sanitized.IsSuccess, sanitized.Error?.Message);
        var output = sanitized.Value.Bytes;
        var e1 = Enumerable.Range(0, output.Length - 1).Count(i => output[i] == 0xFF && output[i + 1] == 0xE1);
        var da = Enumerable.Range(0, output.Length - 1).Count(i => output[i] == 0xFF && output[i + 1] == 0xDA);
        Assert.Equal(0, e1);
        Assert.Equal(2, da);
    }

    [Fact]
    public void A_jpeg_without_an_end_marker_is_refused()
    {
        var input = Jpeg(scan: [0x01, 0x02])[..^2];

        Assert.Equal("identity.logo_format", LogoSanitizer.Sanitize(input).Error!.Code);
    }

    private static byte[] Png(params (string Type, byte[] Data)[] chunks)
    {
        var bytes = new List<byte>(PngSignature);
        foreach (var (type, data) in chunks)
        {
            bytes.AddRange(Chunk(type, data));
        }

        return bytes.ToArray();
    }

    /// <summary>A chunk as the format defines it. The CRC is left zero: the sanitizer copies chunks, it does not validate pixels.</summary>
    private static byte[] Chunk(string type, byte[] data)
    {
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint) data.Length);
        Encoding.ASCII.GetBytes(type, chunk.AsSpan(4));
        data.CopyTo(chunk.AsSpan(8));
        return chunk;
    }

    /// <summary>SOI, APP0, APP1 (EXIF-shaped), SOF0 of the given size, SOS with the given scan payload, EOI, then any trailing bytes.</summary>
    private static byte[] Jpeg(int width = 1, int height = 1, byte[]? scan = null, byte[]? trailing = null, byte frame = 0xC0)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };
        bytes.AddRange(Segment(0xE0, 14));
        bytes.AddRange(Segment(0xE1, 14));
        var sof = Segment(frame, 9);
        sof[4] = 8;
        BinaryPrimitives.WriteUInt16BigEndian(sof.AsSpan(5), (ushort) height);
        BinaryPrimitives.WriteUInt16BigEndian(sof.AsSpan(7), (ushort) width);
        bytes.AddRange(sof);
        bytes.AddRange(Segment(0xDA, 0));
        bytes.AddRange(scan ?? []);
        bytes.AddRange([0xFF, 0xD9]);
        bytes.AddRange(trailing ?? []);
        return bytes.ToArray();
    }

    /// <summary>An IHDR body: width, height, 8-bit RGBA, no interlace.</summary>
    private static byte[] Ihdr(uint width, uint height)
    {
        var data = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(data, width);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), height);
        data[8] = 8;
        data[9] = 6;
        return data;
    }

    private static byte[] Segment(byte marker, int payloadLength)
    {
        var segment = new byte[4 + payloadLength];
        segment[0] = 0xFF;
        segment[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort) (2 + payloadLength));
        return segment;
    }

    /// <summary>Every marker byte a walker sees, skipping segment payloads: enough to tell a dropped APP1 from a kept one.</summary>
    private static List<byte> Markers(byte[] jpeg)
    {
        var markers = new List<byte>();
        var offset = 2;
        while (offset < jpeg.Length)
        {
            if (jpeg[offset] != 0xFF)
            {
                break;
            }

            markers.Add(jpeg[offset + 1]);
            if (jpeg[offset + 1] is 0xDA or 0xD9)
            {
                break;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(offset + 2, 2));
            offset += 2 + length;
        }

        return markers;
    }

}
