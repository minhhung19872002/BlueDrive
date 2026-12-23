using System.Runtime.InteropServices;
using BlueDrive.Application.Features.Storage;

namespace BlueDrive.Infrastructure.Media;

/// <summary>
/// What a picture shows (OD-142, OD-152): the picture's vector is compared with the vector of each phrase of PictureLabels.txt
/// (PictureLabels.bin, made by scripts/picture-labels.py). Both come from SigLIP 2, which puts a picture near the words describing it.
/// </summary>
public sealed class PictureLabels : IPictureLabelNames
{
    public const int Dimensions = 768;
    public const int MaxLabels = 6;
    /// <summary>Measured on 58 photos (docs/00, OD-142): below this the labels are guesses.</summary>
    public const float MinScore = 0.095f;
    /// <summary>A label this much weaker than the best one is not about what the picture shows.</summary>
    public const float MaxBehindBest = 0.04f;

    private sealed record Label(string Code, string English, string Vietnamese, string Words);

    private readonly List<Label> _labels;
    private readonly float[] _vectors;

    public PictureLabels()
    {
        using var text = new StreamReader(Open("PictureLabels.txt"));
        _labels = [.. text.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => !l.StartsWith('#')).Select(l => l.TrimEnd('\r').Split('|'))
            .Select(c => new Label(c[0], c[1], c[2], $"{c[1]} {c[2]} {c[3]}".TrimEnd()))];
        using var bin = new MemoryStream();
        using (var s = Open("PictureLabels.bin")) s.CopyTo(bin);
        _vectors = [.. MemoryMarshal.Cast<byte, Half>(bin.ToArray()).ToArray().Select(h => (float)h)];
        if (_vectors.Length != _labels.Count * Dimensions) throw new InvalidOperationException("PictureLabels.bin does not match PictureLabels.txt: run scripts/picture-labels.py.");
    }

    public IReadOnlyList<string> Codes => [.. _labels.Select(l => l.Code)];

    /// <summary>The labels of a picture with this vector, best first; none when nothing is recognised with confidence.</summary>
    public IReadOnlyList<string> For(ReadOnlySpan<float> picture)
    {
        if (picture.Length != Dimensions) throw new ArgumentException($"A picture has {Dimensions} numbers.", nameof(picture));
        var length = 0f;
        foreach (var x in picture) length += x * x;
        length = MathF.Sqrt(length);
        if (length is 0 || !float.IsFinite(length)) return [];
        var scores = new (string Code, float Score)[_labels.Count];
        for (var i = 0; i < _labels.Count; i++)
        {
            var sum = 0f;
            var row = i * Dimensions;
            for (var k = 0; k < Dimensions; k++) sum += picture[k] * _vectors[row + k];
            scores[i] = (_labels[i].Code, sum / length);
        }
        var least = MathF.Max(MinScore, scores.Max(s => s.Score) - MaxBehindBest);
        return [.. scores.Where(s => s.Score >= least).OrderByDescending(s => s.Score).Take(MaxLabels).Select(s => s.Code)];
    }

    public PictureLabelDto? Name(string code) => _labels.FirstOrDefault(l => l.Code == code) is { } l ? new PictureLabelDto(l.Code, l.English, l.Vietnamese) : null;

    public string Words(IEnumerable<string> codes) => string.Join(' ', codes.Select(c => _labels.FirstOrDefault(l => l.Code == c)?.Words).Where(w => w is not null));

    private static Stream Open(string name) => typeof(PictureLabels).Assembly.GetManifestResourceStream($"BlueDrive.Infrastructure.Media.{name}")
                                               ?? throw new InvalidOperationException($"{name} is not embedded.");
}

/// <summary>Turns a picture into its vector. Only the Worker has the model; elsewhere nothing is available and pictures wait.</summary>
public interface IPictureVectors
{
    bool Available { get; }
    /// <summary>Null when the file is not a picture that can be read.</summary>
    float[]? Read(Stream picture);
}

public sealed class NoPictureVectors : IPictureVectors
{
    public bool Available => false;
    public float[]? Read(Stream picture) => null;
}
