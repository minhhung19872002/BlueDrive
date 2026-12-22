using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace BlueDrive.Infrastructure.Media;

public sealed class OcrOptions
{
    public const string Section = "Ocr";
    public bool Enabled { get; set; } = true;
    /// <summary>Tesseract language packs, installed in the worker image (tesseract-ocr-vie; eng comes with the program).</summary>
    public string Languages { get; set; } = "vie+eng";
}

/// <summary>
/// Text inside pictures and scanned PDFs (OD-152), read by Tesseract. It runs as a separate process with one thread, the lowest priority
/// and a memory limit, so a crafted picture ends that process and not the Worker. Words it is not sure about are dropped: a photo of a
/// tree must not be found under random letters.
/// </summary>
public sealed class Ocr(IOptions<OcrOptions> options, ILogger<Ocr> logger)
{
    /// <summary>A PDF whose own text is shorter than this is a scan (a page number or a stamp may still be text).</summary>
    public const int ScannedPdfChars = 30;
    public const int MaxPdfPages = 50;
    private const double MinConfidence = 60;
    private const int MaxSide = 3000;

    private static readonly HashSet<string> Decoded = ["png", "jpg", "jpeg", "webp", "bmp", "gif"];
    private static readonly HashSet<string> Tiff = ["tif", "tiff"];
    private static readonly HashSet<string> Heif = ["heic", "heif"];

    public static IEnumerable<string> PictureExtensions => Decoded.Concat(Tiff).Concat(Heif);
    public static bool IsPicture(string? extension) =>
        extension?.ToLowerInvariant() is { } e && (Decoded.Contains(e) || Tiff.Contains(e) || Heif.Contains(e));

    /// <summary>False where Tesseract is not installed (development machine) or switched off: files wait, nothing is lost.</summary>
    public async Task<bool> AvailableAsync(CancellationToken ct) =>
        options.Value.Enabled && !OperatingSystem.IsWindows() && (await RunAsync("tesseract", ["--version"], ct)).ExitCode == 0;

    public async Task<string> ReadAsync(string path, string extension, CancellationToken ct)
    {
        var e = extension.ToLowerInvariant();
        var text = e == "pdf" ? await PdfAsync(path, ct)
            : Tiff.Contains(e) ? await RecognizeAsync(path, ct) // every page of a scan, read by Tesseract itself
            : await PictureAsync(path, Heif.Contains(e), ct);
        return DocumentText.Normalize(text);
    }

    private async Task<string> PdfAsync(string path, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var prefix = path + "-ocr";
        var png = prefix + ".png";
        for (var page = 1; page <= MaxPdfPages && sb.Length < DocumentText.MaxChars; page++)
        {
            var n = page.ToString(CultureInfo.InvariantCulture);
            try
            {
                // 2400 pixels on the long side: about 200 dpi for A4, whatever size the page claims to have.
                await RunAsync("pdftoppm", ["-f", n, "-l", n, "-singlefile", "-gray", "-png", "-scale-to", "2400", path, prefix], ct);
                if (!File.Exists(png)) break; // past the last page
                sb.Append(await RecognizeAsync(png, ct)).Append(' ');
            }
            finally { File.Delete(png); }
        }
        return sb.ToString();
    }

    private async Task<string> PictureAsync(string path, bool heif, CancellationToken ct)
    {
        var png = path + "-ocr.png";
        try
        {
            if (heif) await RunAsync("ffmpeg", ["-y", "-v", "error", "-threads", "1", "-i", path, "-frames:v", "1", "-vf", $"scale='min({MaxSide},iw)':-2", png], ct);
            else if (!Prepare(path, png)) return "";
            return File.Exists(png) ? await RecognizeAsync(png, ct) : "";
        }
        finally { File.Delete(png); }
    }

    /// <summary>Upright (a phone stores the turn beside the picture) and not larger than needed. Small pictures stay as they are: enlarged, Tesseract mistook more digits.</summary>
    private static bool Prepare(string path, string png)
    {
        using var codec = SKCodec.Create(path);
        if (codec is null) return false;
        var size = ThumbnailStep.ScaledSize(codec, MaxSide);
        if ((long)size.Width * size.Height > ThumbnailStep.MaxDecodedPixels) return false;
        using var bmp = ThumbnailStep.Decode(codec, size);
        if (bmp is null) return false;
        var largest = Math.Max(bmp.Width, bmp.Height);
        var scale = largest > MaxSide ? (float)MaxSide / largest : 1f;
        var degrees = codec.EncodedOrigin switch
        {
            SKEncodedOrigin.RightTop => 90,
            SKEncodedOrigin.BottomRight => 180,
            SKEncodedOrigin.LeftBottom => 270,
            _ => 0,
        };
        var (w, h) = (Math.Max(1, (int)(bmp.Width * scale)), Math.Max(1, (int)(bmp.Height * scale)));
        using var surface = SKSurface.Create(degrees % 180 == 0 ? new SKImageInfo(w, h) : new SKImageInfo(h, w));
        if (surface is null) return false;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White); // transparent pictures: text on white
        canvas.Translate(degrees is 90 ? h : degrees is 180 ? w : 0, degrees is 180 ? h : degrees is 270 ? w : 0);
        canvas.RotateDegrees(degrees);
        using var image = SKImage.FromBitmap(bmp);
        canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var shot = surface.Snapshot();
        using var data = shot.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(png);
        data.SaveTo(file);
        return true;
    }

    private async Task<string> RecognizeAsync(string picture, CancellationToken ct)
    {
        // --psm 1: finds the text blocks and turns a page scanned sideways or upside down.
        var (code, tsv, error) = await RunAsync("tesseract", [picture, "-", "-l", options.Value.Languages, "--psm", "1", "tsv"], ct);
        if (code != 0) logger.LogInformation("Tesseract không đọc được một trang (mã {Code}): {Error}", code, error.Trim());
        return Words(tsv);
    }

    /// <summary>The words of Tesseract's table (level 5; column 11 = confidence, 12 = text) it is sure about.</summary>
    public static string Words(string tsv)
    {
        var sb = new StringBuilder();
        foreach (var line in tsv.Split('\n'))
        {
            var c = line.TrimEnd('\r').Split('\t');
            if (c.Length < 12 || c[0] != "5" || !double.TryParse(c[10], CultureInfo.InvariantCulture, out var confidence) || confidence < MinConfidence) continue;
            if (c[11].Any(char.IsLetterOrDigit)) sb.Append(Digits(c[11])).Append(' ');
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// With the Vietnamese data, a 6 in a number is often read as "ó" ("202ó", "8ó500447"; 1 number of eight digits in 10), with confidence 90. No
    /// word is made of digits and "ó" alone, so there it is the digit: else the pictures of 2026 would not be found by their year.
    /// </summary>
    private static string Digits(string word) =>
        word.IndexOfAny(['ó', 'Ó']) >= 0 && word.Any(char.IsAsciiDigit) && word.All(ch => ch is 'ó' or 'Ó' || !char.IsLetter(ch)) ? word.Replace('ó', '6').Replace('Ó', '6') : word;

    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(string program, IEnumerable<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("/bin/sh")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        // 1 GB of address space at most, half of the worker container (macOS has no such limit); the program and its arguments are passed apart from the script.
        foreach (var a in new[] { "-c", "ulimit -v 1000000 2>/dev/null; exec nice -n 19 \"$@\"", "ocr", program }.Concat(args)) psi.ArgumentList.Add(a);
        psi.Environment["OMP_THREAD_LIMIT"] = "1";
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Không chạy được {program}");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            var stdout = p.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = p.StandardError.ReadToEndAsync(timeout.Token);
            await p.WaitForExitAsync(timeout.Token);
            return (p.ExitCode, await stdout, await stderr);
        }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);
            if (ct.IsCancellationRequested) throw;
            return (-1, "", "quá 2 phút");
        }
    }
}
