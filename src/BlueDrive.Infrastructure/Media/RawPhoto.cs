using SkiaSharp;

namespace BlueDrive.Infrastructure.Media;

/// <summary>
/// OD-121: camera RAW files (CR2, CR3, NEF, ARW, DNG, ORF, RW2, RAF…) cannot be developed here, but every camera stores a JPEG of the
/// shot inside the file (often full size) for its own screen. The largest JPEG found is the picture of the file.
/// </summary>
public static class RawPhoto
{
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "cr2", "cr3", "nef", "nrw", "arw", "dng", "orf", "rw2", "raf", "pef", "srw",
    };

    /// <summary>Start-of-image markers looked at; compressed sensor data holds a few by chance, never this many real previews.</summary>
    private const int MaxCandidates = 64;

    /// <summary>The largest embedded JPEG, decoded at the smallest scale still at least <paramref name="atLeast"/> wide or high; null when none decodes.</summary>
    public static SKBitmap? ExtractPreview(string path, int atLeast, long maxDecodedPixels)
    {
        using var data = SKData.Create(path);
        // A RAW file is tens of MB; past 2 GB it is no camera file (and a span cannot hold it).
        if (data is null || data.Size > int.MaxValue) return null;
        var length = (long)data.Size;
        var candidates = new List<(long Offset, long Pixels)>();
        var found = 0;
        var bytes = data.AsSpan();
        for (var i = 0; i + 3 < bytes.Length && found < MaxCandidates; i++)
        {
            if (bytes[i] != 0xFF || bytes[i + 1] != 0xD8 || bytes[i + 2] != 0xFF) continue;
            found++;
            // The sensor data of CR2/DNG is a lossless JPEG too (and the largest): only ordinary pictures count.
            if (IsPicture(bytes[i..]))
            {
                using var sub = data.Subset((ulong)i, (ulong)(length - i));
                using var codec = SKCodec.Create(sub);
                if (codec is { EncodedFormat: SKEncodedImageFormat.Jpeg }) candidates.Add((i, (long)codec.Info.Width * codec.Info.Height));
            }
            i += 2;
        }
        foreach (var (offset, _) in candidates.OrderByDescending(c => c.Pixels))
        {
            using var sub = data.Subset((ulong)offset, (ulong)(length - offset));
            using var codec = SKCodec.Create(sub);
            if (codec is null) continue;
            var size = ThumbnailStep.ScaledSize(codec, atLeast);
            if ((long)size.Width * size.Height > maxDecodedPixels) continue;
            if (ThumbnailStep.Decode(codec, size) is { } bmp) return bmp;
        }
        return null;
    }

    /// <summary>Walks the JPEG segments to its frame header: baseline or progressive (SOF0–SOF2), not lossless, hierarchical or arithmetic.</summary>
    public static bool IsPicture(ReadOnlySpan<byte> jpeg)
    {
        var p = 2;
        while (p + 4 <= jpeg.Length && p < 1 << 20)
        {
            if (jpeg[p] != 0xFF) return false;
            var marker = jpeg[p + 1];
            if (marker == 0xFF) { p++; continue; }
            if (marker is 0xC0 or 0xC1 or 0xC2) return true;
            if (marker is >= 0xC3 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC || marker is 0xDA or 0xD9) return false;
            p += 2 + ((jpeg[p + 2] << 8) | jpeg[p + 3]);
        }
        return false;
    }
}
