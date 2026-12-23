using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Monitoring;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using nClam;
using SkiaSharp;

namespace BlueDrive.Infrastructure.Media;

/// <summary>Thumbnail/preview keys may carry the wrapped data key: "{storageKey}#{wrappedKey}".</summary>
public static class DerivedKeys
{
    public static string Compose(StoredContent c) => c.WrappedKey is null ? c.StorageKey : $"{c.StorageKey}#{c.WrappedKey}";

    public static (string Key, bool Encrypted, string? Wrapped) Parse(string composed)
    {
        var i = composed.IndexOf('#');
        return i < 0 ? (composed, false, null) : (composed[..i], true, composed[(i + 1)..]);
    }
}

/// <summary>Decrypts a version to a local temp file for external tools (ffmpeg, pdftoppm, clamd).</summary>
public sealed class PlainCopy(IFileContentService content, IOptions<StorageOptions> options)
{
    public async Task<string> ExtractAsync(FileVersion v, string extension, CancellationToken ct)
    {
        Directory.CreateDirectory(options.Value.TempDirectory);
        var path = Path.Combine(options.Value.TempDirectory, $"proc-{Guid.NewGuid():N}.{extension}");
        await using var src = await content.OpenReadAsync(v, ct);
        await using var dst = File.Create(path);
        await src.CopyToAsync(dst, ct);
        return path;
    }
}

public sealed class ClamAvOptions
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "clamav";
    public int Port { get; set; } = 3310;
    /// <summary>Must match clamd's StreamMaxLength (compose sets both from CLAMAV_MAX_SCAN_MB); clamd's default is only 25 MB.</summary>
    public int MaxScanMegabytes { get; set; } = 200;
}

public sealed class ClamAvScanPolicy(IOptions<ClamAvOptions> options) : IMalwareScanPolicy
{
    public bool Enabled => options.Value.Enabled;
    public long MaxScanBytes => options.Value.MaxScanMegabytes * 1024L * 1024L;
}

/// <summary>The scanner kept failing on this version; thrown so the job is retried, and recorded as Failed on the last attempt.</summary>
public sealed class MalwareScanUnavailableException(string message) : IOException(message);

/// <summary>Malware scan (ClamAV). Infected files are quarantined: downloads are refused, an alert is raised.</summary>
public sealed class MalwareScanStep(IMalwareScanPolicy policy, IOptions<ClamAvOptions> options, IFileContentService content, IAlertService alerts, IAuditLogger audit,
    ILogger<MalwareScanStep> logger) : IFileProcessingStep
{
    public FileProcessingStage Stage => FileProcessingStage.Scan;
    public int Order => 10;

    public async Task<bool> RunAsync(StoredFile file, FileVersion version, CancellationToken ct)
    {
        if (!policy.Enabled)
        {
            file.ScanStatus = ScanStatus.Skipped;
            return true;
        }
        if (version.SizeBytes > policy.MaxScanBytes)
        {
            // clamd would refuse the stream ("INSTREAM size limit exceeded"): retrying can never succeed.
            file.ScanStatus = ScanStatus.TooLarge;
            logger.LogInformation("Bỏ qua quét virus tệp {FileId}: {Size} byte vượt giới hạn {Max} byte", file.Id, version.SizeBytes, policy.MaxScanBytes);
            return true;
        }
        file.ScanStatus = ScanStatus.Scanning;
        var clam = new ClamClient(options.Value.Host, options.Value.Port) { MaxStreamSize = policy.MaxScanBytes };
        await using var stream = await content.OpenReadAsync(version, ct);
        ClamScanResult result;
        try { result = await clam.SendAndScanFileAsync(stream, ct); }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException or MaxStreamSizeExceededException)
        {
            if (ex is MaxStreamSizeExceededException)
            {
                file.ScanStatus = ScanStatus.TooLarge;
                return true;
            }
            throw new MalwareScanUnavailableException($"Không kết nối được ClamAV: {ex.Message}");
        }
        switch (result.Result)
        {
            case ClamScanResults.Clean:
                file.ScanStatus = ScanStatus.Clean;
                return true;
            case ClamScanResults.VirusDetected:
                file.ScanStatus = ScanStatus.Infected;
                var virus = string.Join(", ", result.InfectedFiles?.Select(i => i.VirusName) ?? []);
                await alerts.RaiseAsync(AlertType.MalwareDetected, AlertSeverity.Critical,
                    $"Phát hiện mã độc ({virus}) trong tệp \"{file.Name}\" do người dùng tải lên. Tệp đã bị cách ly.", file.CreatedBy, file.WorkspaceId, ct: ct);
                await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.File, file.Id, file.Name, file.WorkspaceId, new { quarantine = true, virus }), ct);
                return false;
            default:
                if (result.RawResult?.Contains("size limit exceeded", StringComparison.OrdinalIgnoreCase) == true)
                {
                    // clamd configured with a smaller StreamMaxLength than ClamAv:MaxScanMegabytes.
                    logger.LogWarning("ClamAV từ chối tệp {FileId} vì vượt StreamMaxLength; kiểm tra CLAMAV_MAX_SCAN_MB", file.Id);
                    file.ScanStatus = ScanStatus.TooLarge;
                    return true;
                }
                logger.LogWarning("ClamAV không quét được tệp {FileId}: {Raw}", file.Id, result.RawResult);
                throw new MalwareScanUnavailableException($"ClamAV trả lỗi: {result.RawResult}");
        }
    }

    /// <summary>Retries are exhausted: record it (the file becomes downloadable with a warning) and tell the administrators.</summary>
    public async Task MarkFailedAsync(StoredFile file, string reason, CancellationToken ct)
    {
        file.ScanStatus = ScanStatus.Failed;
        await alerts.RaiseAsync(AlertType.MalwareScanFailed, AlertSeverity.Warning,
            $"Không quét virus được tệp \"{file.Name}\" sau nhiều lần thử ({reason}). Kiểm tra dịch vụ ClamAV.", file.CreatedBy, file.WorkspaceId, ct: ct);
    }
}

/// <summary>Metadata + thumbnail (320px) and preview (1600px) generation for images, video, audio, PDF, design files and Office documents.</summary>
public sealed class ThumbnailStep(IFileContentService content, PlainCopy plain, IOfficeEditorProvider office, IContentTicketService tickets, ILogger<ThumbnailStep> logger)
    : IFileProcessingStep
{
    public FileProcessingStage Stage => FileProcessingStage.Derivatives;
    public int Order => 20;
    private const int ThumbSize = 320, PreviewSize = 1600;

    public async Task<bool> RunAsync(StoredFile file, FileVersion version, CancellationToken ct)
    {
        try
        {
            switch (file.MediaType)
            {
                case MediaType.Image: await ImageAsync(file, version, ct); break;
                case MediaType.Video: await VideoAsync(file, version, ct); break;
                case MediaType.Audio: await AudioAsync(file, version, ct); break;
                case MediaType.Pdf: await PdfAsync(file, version, ct); break;
                case MediaType.Design: await DesignAsync(file, version, ct); break;
                case MediaType.Document or MediaType.Spreadsheet or MediaType.Presentation when office.CanView(file.Extension): await OfficeAsync(file, version, ct); break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Previews are best-effort: a broken thumbnail must never block the file.
            logger.LogWarning(ex, "Không tạo được ảnh thu nhỏ cho {FileId} ({Ext})", file.Id, file.Extension);
        }
        return true;
    }

    private async Task<string> SaveImageAsync(Guid fileId, SKBitmap source, int max, CancellationToken ct)
    {
        var scale = Math.Min(1.0, (double)max / Math.Max(source.Width, source.Height));
        var w = Math.Max(1, (int)(source.Width * scale));
        var h = Math.Max(1, (int)(source.Height * scale));
        using var resized = scale < 1 ? source.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKCubicResampler.Mitchell)) : source.Copy();
        // JPEG has no alpha: flatten transparent images (PNG logos, icons) onto white instead of black.
        using var flat = new SKBitmap(new SKImageInfo(resized.Width, resized.Height, SKColorType.Rgb888x, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.White);
            using var src = SKImage.FromBitmap(resized);
            canvas.DrawImage(src, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
        }
        using var image = SKImage.FromBitmap(flat);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 82);
        await using var ms = new MemoryStream(data.ToArray());
        return DerivedKeys.Compose(await content.SaveAsync(ms, $"thumbs/{fileId:N}", ct));
    }

    private async Task StoreBitmapAsync(StoredFile file, SKBitmap bmp, bool withPreview, CancellationToken ct)
    {
        file.ThumbnailKey = await SaveImageAsync(file.Id, bmp, ThumbSize, ct);
        if (withPreview) file.PreviewKey = await SaveImageAsync(file.Id, bmp, PreviewSize, ct);
    }

    /// <summary>
    /// Review B4: an image whose decoded size would pass this many pixels (256 MB in RGBA) gets no thumbnail — a 30 000 × 30 000 PNG is
    /// 3.6 GB of pixels, or a decompression bomb, and would run the Worker out of memory. JPEGs decode scaled down (1/8 at most), so
    /// photos of any camera stay well below it.
    /// </summary>
    public const long MaxDecodedPixels = 64_000_000;

    private async Task ImageAsync(StoredFile file, FileVersion version, CancellationToken ct)
    {
        // Decoded from a temporary file (a seekable stream), never a whole copy in memory.
        var tmp = await plain.ExtractAsync(version, file.Extension, ct);
        try
        {
            PhotoMetadata.Apply(file, tmp);
            if (RawPhoto.Extensions.Contains(file.Extension ?? ""))
            {
                using var raw = RawPhoto.ExtractPreview(tmp, PreviewSize, MaxDecodedPixels);
                if (raw is null) return;
                (file.Width, file.Height) = (raw.Width, raw.Height);
                // Browsers show no RAW file: the preview is always made, it is what the viewer shows.
                await StoreBitmapAsync(file, raw, true, ct);
                return;
            }
            SKBitmap? bmp = null;
            using (var codec = SKCodec.Create(tmp))
            {
                if (codec is not null)
                {
                    var (w, h) = (codec.Info.Width, codec.Info.Height);
                    file.Width = w;
                    file.Height = h;
                    var size = ScaledSize(codec, PreviewSize);
                    if ((long)size.Width * size.Height > MaxDecodedPixels) return;
                    bmp = Decode(codec, size);
                    if (bmp is null) return;
                }
            }
            // HEIC/TIFF/SVG: let ffmpeg rasterize the first frame.
            bmp ??= await FfmpegFrameAsync(tmp, null, ct);
            if (bmp is null) return;
            using (bmp)
            {
                if (file.Width is null or 0) (file.Width, file.Height) = (bmp.Width, bmp.Height);
                var largest = Math.Max(file.Width ?? bmp.Width, file.Height ?? bmp.Height);
                await StoreBitmapAsync(file, bmp, largest > PreviewSize || file.Extension is "heic" or "heif" or "tif" or "tiff" or "bmp", ct);
            }
        }
        finally { File.Delete(tmp); }
    }

    /// <summary>The smallest size the codec decodes to (JPEG: 1/2, 1/4, 1/8; others: full size) that is still at least <paramref name="atLeast"/> wide or high.</summary>
    public static SKSizeI ScaledSize(SKCodec codec, int atLeast)
    {
        var info = codec.Info;
        var largest = Math.Max(info.Width, info.Height);
        var size = largest > atLeast ? codec.GetScaledDimensions((float)atLeast / largest) : info.Size;
        return Math.Max(size.Width, size.Height) < Math.Min(atLeast, largest) ? info.Size : size;
    }

    public static SKBitmap? Decode(SKCodec codec, SKSizeI size)
    {
        var info = codec.Info;
        var target = info.WithSize(size.Width, size.Height).WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Premul);
        var bmp = new SKBitmap(target);
        var result = codec.GetPixels(target, bmp.GetPixels());
        if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput) return bmp;
        bmp.Dispose();
        return null;
    }

    private async Task VideoAsync(StoredFile file, FileVersion version, CancellationToken ct)
    {
        var tmp = await plain.ExtractAsync(version, file.Extension, ct);
        try
        {
            await ProbeAsync(file, tmp, ct);
            var at = file.DurationSeconds is > 4 ? 3 : 0;
            using var bmp = await FfmpegFrameAsync(tmp, at, ct);
            if (bmp is not null) await StoreBitmapAsync(file, bmp, false, ct);
        }
        finally { File.Delete(tmp); }
    }

    private async Task AudioAsync(StoredFile file, FileVersion version, CancellationToken ct)
    {
        var tmp = await plain.ExtractAsync(version, file.Extension, ct);
        try
        {
            // Embedded cover art shows up as a video stream; without one ffmpeg has nothing to extract.
            if (!await ProbeAsync(file, tmp, ct)) return;
            using var cover = await FfmpegFrameAsync(tmp, null, ct);
            if (cover is not null) await StoreBitmapAsync(file, cover, false, ct);
        }
        finally { File.Delete(tmp); }
    }

    private async Task PdfAsync(StoredFile file, FileVersion version, CancellationToken ct)
    {
        var tmp = await plain.ExtractAsync(version, "pdf", ct);
        try
        {
            using var bmp = await PdfFirstPageAsync(tmp, ct);
            if (bmp is not null) await StoreBitmapAsync(file, bmp, true, ct);
        }
        finally { File.Delete(tmp); }
    }

    private static async Task<SKBitmap?> PdfFirstPageAsync(string tmp, CancellationToken ct)
    {
        var outPrefix = tmp + "-p";
        var jpg = outPrefix + ".jpg";
        try
        {
            await RunAsync("pdftoppm", ["-f", "1", "-l", "1", "-singlefile", "-jpeg", "-scale-to", PreviewSize.ToString(), tmp, outPrefix], ct);
            return File.Exists(jpg) ? SKBitmap.Decode(jpg) : null;
        }
        finally { if (File.Exists(jpg)) File.Delete(jpg); }
    }

    /// <summary>OD-126: Photoshop, Illustrator and InDesign files; the preview is always made, it is what the viewer shows.</summary>
    private async Task DesignAsync(StoredFile file, FileVersion version, CancellationToken ct)
    {
        var tmp = await plain.ExtractAsync(version, file.Extension, ct);
        try
        {
            SKBitmap? bmp = null;
            if (DesignPreview.PsdSize(tmp) is { } size)
            {
                (file.Width, file.Height) = size;
                try { bmp = await FfmpegFrameAsync(tmp, null, ct, DesignPreview.MaxPsdPixels); }
                catch (IOException ex) { logger.LogInformation(ex, "ffmpeg không đọc được {FileId}, dùng ảnh nhúng trong tệp", file.Id); }
                // Too large, or colours ffmpeg does not know (Lab, duotone…): the small JPEG Photoshop stores for file managers.
                bmp ??= RawPhoto.ExtractPreview(tmp, PreviewSize, MaxDecodedPixels);
            }
            else bmp = DesignPreview.IsPdf(tmp) ? await PdfFirstPageAsync(tmp, ct) : DesignPreview.XmpThumbnail(tmp);
            if (bmp is null) return;
            using (bmp) await StoreBitmapAsync(file, bmp, true, ct);
        }
        finally { File.Delete(tmp); }
    }

    private async Task OfficeAsync(StoredFile file, FileVersion version, CancellationToken ct)
    {
        if (file.CreatedBy is not { } owner) return;
        var ticket = tickets.Issue(new ContentTicket(owner, "file", file.Id, version.Id, true, null, null, FromVault: true), TimeSpan.FromMinutes(30));
        var png = await office.RenderThumbnailAsync($"{office.CallbackBaseUrl}/api/v1/content/{Uri.EscapeDataString(ticket)}", file.Extension, $"thumb-{version.Id:N}", ct);
        if (png is null) return;
        using var bmp = SKBitmap.Decode(png);
        if (bmp is not null) await StoreBitmapAsync(file, bmp, true, ct);
    }

    /// <summary>Reads duration and picture size; returns true when the file has a video (or cover art) stream.</summary>
    private static async Task<bool> ProbeAsync(StoredFile file, string path, CancellationToken ct)
    {
        var json = await RunAsync("ffprobe", ["-v", "quiet", "-print_format", "json", "-show_format", "-show_streams", path], ct);
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        if (doc.RootElement.TryGetProperty("format", out var fmt) && fmt.TryGetProperty("duration", out var d)
            && double.TryParse(d.GetString(), CultureInfo.InvariantCulture, out var seconds)) file.DurationSeconds = Math.Round(seconds, 2);
        if (doc.RootElement.TryGetProperty("streams", out var streams))
            foreach (var s in streams.EnumerateArray())
                if (s.TryGetProperty("codec_type", out var t) && t.GetString() == "video" && s.TryGetProperty("width", out var w) && s.TryGetProperty("height", out var h))
                {
                    file.Width = w.GetInt32();
                    file.Height = h.GetInt32();
                    return true;
                }
        return false;
    }

    private static async Task<SKBitmap?> FfmpegFrameAsync(string path, double? atSeconds, CancellationToken ct, long? maxPixels = null)
    {
        var output = path + "-frame.jpg";
        var args = new List<string> { "-y", "-v", "error" };
        if (atSeconds is { } s) args.AddRange(["-ss", s.ToString(CultureInfo.InvariantCulture)]);
        if (maxPixels is { } max) args.AddRange(["-max_pixels", max.ToString(CultureInfo.InvariantCulture)]);
        args.AddRange(["-i", path, "-frames:v", "1", "-vf", $"scale='min({PreviewSize},iw)':-2", output]);
        try
        {
            await RunAsync("ffmpeg", args, ct);
            return File.Exists(output) ? SKBitmap.Decode(output) : null;
        }
        finally { if (File.Exists(output)) File.Delete(output); }
    }

    private static async Task<string> RunAsync(string exe, IEnumerable<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Không chạy được {exe}");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var stdout = p.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = p.StandardError.ReadToEndAsync(timeout.Token);
        await p.WaitForExitAsync(timeout.Token);
        var output = await stdout;
        if (p.ExitCode != 0) throw new IOException($"{exe} lỗi (mã {p.ExitCode}): {(await stderr).Trim()}");
        return output;
    }
}
