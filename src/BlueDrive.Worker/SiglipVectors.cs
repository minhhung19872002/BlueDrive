using BlueDrive.Infrastructure.Media;
using Microsoft.Extensions.Configuration;
using Microsoft.ML.OnnxRuntime;
using SkiaSharp;

namespace BlueDrive.Worker;

/// <summary>
/// The picture half of SigLIP 2 (google/siglip2-base-patch16-224, Apache-2.0), 55 MB, downloaded into the worker image. Loaded at the first
/// picture, on one thread; pictures never leave the server.
/// </summary>
public sealed class SiglipVectors(IConfiguration config) : IPictureVectors, IDisposable
{
    private const int Side = 224;
    private readonly string _path = config["PictureLabels:Model"] ?? "";
    private readonly Lock _gate = new();
    private InferenceSession? _session;

    public bool Available => config.GetValue("PictureLabels:Enabled", true) && _path.Length > 0 && File.Exists(_path);

    public float[]? Read(Stream picture)
    {
        using var data = SKData.Create(picture);
        using var source = data is null ? null : SKBitmap.Decode(data);
        if (source is null) return null;
        using var scaled = source.Resize(new SKImageInfo(Side, Side, SKColorType.Rgba8888, SKAlphaType.Opaque), new SKSamplingOptions(SKCubicResampler.CatmullRom));
        if (scaled is null) return null;
        // Channels first, -1 … 1 (the model's preprocessor_config.json).
        var pixels = scaled.GetPixelSpan();
        var input = new float[3 * Side * Side];
        for (var y = 0; y < Side; y++)
            for (var x = 0; x < Side; x++)
                for (var c = 0; c < 3; c++)
                    input[c * Side * Side + y * Side + x] = pixels[y * scaled.RowBytes + x * 4 + c] / 127.5f - 1;
        lock (_gate)
        {
            if (_session is null)
            {
                using var options = new SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1, EnableCpuMemArena = false };
                _session = new InferenceSession(_path, options);
            }
            using var tensor = OrtValue.CreateTensorValueFromMemory(input, [1, 3, Side, Side]);
            using var run = new RunOptions();
            using var output = _session.Run(run, new Dictionary<string, OrtValue> { ["pixel_values"] = tensor }, ["pooler_output"]);
            return output[0].GetTensorDataAsSpan<float>().ToArray();
        }
    }

    public void Dispose() => _session?.Dispose();
}
