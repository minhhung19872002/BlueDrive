using System.Buffers.Binary;
using System.Buffers.Text;
using SkiaSharp;

namespace BlueDrive.Infrastructure.Media;

/// <summary>
/// OD-126: pictures of design files. Photoshop files hold the merged picture (ffmpeg reads it), Illustrator files saved with "PDF
/// compatible" are PDFs; InDesign and older Illustrator files only carry a small JPEG of the first page in their XMP metadata.
/// </summary>
public static class DesignPreview
{
    /// <summary>ffmpeg refuses a larger picture instead of running the Worker out of memory (400 MB in RGBA; an A1 poster at 300 dpi is 70 M).</summary>
    public const long MaxPsdPixels = 100_000_000;

    public static bool IsPdf(string path)
    {
        // Illustrator may write a few bytes before the header, like other PDF writers.
        Span<byte> head = stackalloc byte[1024];
        using var f = File.OpenRead(path);
        return head[..f.ReadAtLeast(head, head.Length, false)].IndexOf("%PDF-"u8) >= 0;
    }

    /// <summary>Width and height in the header of a Photoshop file; null when it is not one.</summary>
    public static (int Width, int Height)? PsdSize(string path)
    {
        Span<byte> head = stackalloc byte[26];
        using var f = File.OpenRead(path);
        if (f.ReadAtLeast(head, head.Length, false) < head.Length || !head[..4].SequenceEqual("8BPS"u8)) return null;
        var (height, width) = (BinaryPrimitives.ReadInt32BigEndian(head[14..]), BinaryPrimitives.ReadInt32BigEndian(head[18..]));
        return width > 0 && height > 0 ? (width, height) : null;
    }

    /// <summary>The largest page picture in the XMP metadata (<c>xmpGImg:image</c>, a JPEG in base64), or null.</summary>
    public static SKBitmap? XmpThumbnail(string path)
    {
        using var data = SKData.Create(path);
        if (data is null || data.Size > int.MaxValue) return null;
        var bytes = data.AsSpan();
        SKBitmap? best = null;
        var start = "xmpGImg:image>"u8;
        for (var found = 0; found < 32; found++)
        {
            var at = bytes.IndexOf(start);
            if (at < 0) break;
            bytes = bytes[(at + start.Length)..];
            var end = bytes.IndexOf((byte)'<');
            if (end < 0) break;
            var jpeg = Decode(bytes[..end]);
            bytes = bytes[end..];
            if (jpeg is null) continue;
            using var codec = SKCodec.Create(new MemoryStream(jpeg));
            if (codec is not { EncodedFormat: SKEncodedImageFormat.Jpeg } || (long)codec.Info.Width * codec.Info.Height > ThumbnailStep.MaxDecodedPixels) continue;
            if (best is not null && codec.Info.Width <= best.Width) continue;
            if (ThumbnailStep.Decode(codec, codec.Info.Size) is not { } bmp) continue;
            best?.Dispose();
            best = bmp;
        }
        return best;
    }

    /// <summary>Base64 broken into lines, written as real line breaks or as the entity <c>&amp;#xA;</c>.</summary>
    private static byte[]? Decode(ReadOnlySpan<byte> text)
    {
        var clean = new byte[text.Length];
        var n = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '&')
            {
                var end = text[i..].IndexOf((byte)';');
                if (end < 0) return null;
                i += end;
            }
            else if (text[i] > ' ') clean[n++] = text[i];
        }
        var result = new byte[Base64.GetMaxDecodedFromUtf8Length(n)];
        return n > 0 && Base64.DecodeFromUtf8(clean.AsSpan(0, n), result, out _, out var written) == System.Buffers.OperationStatus.Done ? result[..written] : null;
    }
}
